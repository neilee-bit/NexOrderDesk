-- PromoSys v0.6.5 - every order goes to Finance; Finance prices orders and adds payments; added price items
-- Additive and safe to run again.

-- 1) every new order is checked by Finance - also the ones the Order Clerk adds directly (they stay in production,
--    Finance checks the price and the payments next to it)
create or replace function public._finance_on_submit() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.status = 'submitted' and (tg_op = 'INSERT' or old.status is distinct from 'submitted' or new.submit_count <> old.submit_count) then
    if new.origin in ('marketing', 'clerk') and finance_required() then
      new.finance_status := 'pending'; new.finance_at := null; new.finance_by := null; new.finance_by_name := ''; new.finance_note := '';
    else
      new.finance_status := 'not_required';
    end if;
  end if;
  return new;
end $$;

-- 2) Finance checks Order Clerk orders too (already approved): OK, or "not OK" with the reason - the order is not stopped,
--    the Order Clerk gets the reason
do $$
declare d text;
begin
  d := pg_get_functiondef('public.finance_review'::regproc);
  if position('v0.6.5' in d) = 0 then
    d := replace(d,
      $q$if o.status <> 'submitted' then raise exception 'This order is not waiting for a check any more (it is %).', o.status; end if;$q$,
      $q$-- v0.6.5: Order Clerk orders are checked while they are in production
  if o.status = 'approved' and o.finance_status in ('pending', 'rejected') then
    if not p_ok and coalesce(trim(p_note), '') = '' then raise exception 'Write the reason, so the Order Clerk can correct the price / payment.'; end if;
    update orders set finance_status = case when p_ok then 'approved' else 'rejected' end, finance_by = v_me.id, finance_by_name = v_me.display_name,
                      finance_at = now(), finance_note = left(coalesce(trim(p_note), ''), 2000), activity_at = now(), updated_at = now()
     where id = p_id;
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    values (p_id, case when p_ok then 'finance_ok' else 'finance_note' end,
            case when p_ok then 'Payment checked - FIN. OK by ' || v_me.display_name else left('Finance: ' || trim(p_note), 2000) end,
            v_me.id, v_me.display_name, case when p_ok then null else coalesce(o.approved_by, o.created_by) end);
    select * into o from orders where id = p_id;
    return o;
  end if;
  if o.status <> 'submitted' then raise exception 'This order is not waiting for a check any more (it is %).', o.status; end if;$q$);
    execute d;
  end if;
end $$;

-- 3) unit prices: Finance at any time, the Order Clerk for the orders they add, Marketing for their own before approval;
--    added items ("item1".."item30") keep their own quantity like "manual"
create or replace function public._pricing_total(p_pricing jsonb, p_sheet jsonb, p_price text)
returns numeric language sql immutable as $$
  select case
    when jsonb_typeof(p_pricing->'lines') = 'array' and jsonb_array_length(p_pricing->'lines') > 0 then
      greatest(0, round(coalesce((select sum(round(
                  case when l->>'key' = 'manual' or l->>'key' ~ '^item[0-9]{1,2}$' then _num(l->>'qty') else _size_qty(p_sheet, l->>'key') end * _num(l->>'unit'), 2))
               from jsonb_array_elements(p_pricing->'lines') l), 0)
           - _num(p_pricing->>'discount') + _num(p_pricing->>'extra'), 2))
    else round(_num(regexp_replace(coalesce(p_price, ''), '[^0-9.]', '', 'g')), 2)
  end
$$;

create or replace function public.save_pricing(p_order uuid, p_pricing jsonb)
returns order_finance language plpgsql security definer set search_path = public as $$
declare o orders; v_lines jsonb;
begin
  select * into o from orders where id = p_order;
  if o.id is null then raise exception 'Order not found.'; end if;
  if not (is_admin() or can_finance() or (is_clerk() and o.origin = 'clerk') or (is_marketing() and o.created_by = auth.uid())) then
    raise exception 'Only Finance, the Order Clerk (for the orders they add) or Marketing (for their orders) can change the prices.';
  end if;
  if o.status = 'approved' and not (is_admin() or can_finance() or (is_clerk() and o.origin = 'clerk')) then
    raise exception 'The order is approved - only Finance or the Admin can change its prices now.';
  end if;
  select coalesce(jsonb_agg(jsonb_build_object(
           'key', left(l->>'key', 20), 'label', left(coalesce(l->>'label', ''), 60),
           'unit', round(greatest(0, _num(l->>'unit')), 2), 'qty', greatest(0, _num(l->>'qty'))::int)), '[]'::jsonb)
    into v_lines
    from jsonb_array_elements(case when jsonb_typeof(p_pricing->'lines') = 'array' then p_pricing->'lines' else '[]'::jsonb end) l
   where l->>'key' in ('adultShort', 'adultLong', 'kids', 'ps', 'bottom', 'optional', 'flags', 'manual')
      or l->>'key' ~ '^item[0-9]{1,2}$';
  insert into order_finance (order_id) values (p_order) on conflict (order_id) do nothing;
  update order_finance set pricing = jsonb_build_object('lines', v_lines,
            'discount', round(greatest(0, _num(p_pricing->>'discount')), 2), 'extra', round(greatest(0, _num(p_pricing->>'extra')), 2)),
         updated_at = now()
   where order_id = p_order;
  perform _pay_recompute(p_order);
  update order_finance set price = case when total > 0 then 'Rs ' || to_char(total, 'FM999,999,999,990.00') else price end
   where order_id = p_order;
  return (select f from order_finance f where order_id = p_order);
end $$;

-- 4) Finance can add payments and their slips
do $$
declare d text;
begin
  d := pg_get_functiondef('public.add_payment'::regproc);
  if position('can_finance() or (is_marketing()' in d) = 0 then
    d := replace(d, 'if not (is_admin() or is_clerk() or (is_marketing() and o.created_by = v_me.id)) then',
                    'if not (is_admin() or is_clerk() or can_finance() or (is_marketing() and o.created_by = v_me.id)) then');
    d := replace(d, 'Only Marketing (for their orders), the Order Clerk or the Admin can add payments.',
                    'Only Marketing (for their orders), the Order Clerk, Finance or the Admin can add payments.');
    execute d;
  end if;
end $$;

drop policy if exists storage_insert on storage.objects;
create policy storage_insert on storage.objects for insert to authenticated with check (
  ((bucket_id = 'sheet-assets') and can_view_sheets())
  or ((bucket_id = 'documents') and (is_clerk() or is_admin()))
  or ((bucket_id = 'attachments') and (is_clerk() or is_marketing() or is_admin() or can_finance())));
drop policy if exists storage_update on storage.objects;
create policy storage_update on storage.objects for update to authenticated using (
  ((bucket_id = 'sheet-assets') and can_view_sheets())
  or ((bucket_id = 'documents') and (is_clerk() or is_admin()))
  or ((bucket_id = 'attachments') and (is_clerk() or is_marketing() or is_admin() or can_finance())));

-- 5) Payments: every order that is not fully paid - also the ones without a price yet (to be priced)
create or replace function public.payment_orders(p_view text, p_search text default '', p_limit integer default 300)
returns jsonb language sql stable set search_path = public as $$
  select coalesce(jsonb_agg(r order by r_sort), '[]'::jsonb) from (
    select jsonb_build_object(
             'id', o.id, 'order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer,
             'customer_number', o.customer_number, 'coordinator', o.coordinator, 'delivery_date', o.delivery_date,
             'status', o.status, 'production_status', o.production_status, 'current_stage', o.current_stage,
             'completed_at', o.completed_at, 'preview', o.preview, 'created_at', o.created_at, 'order_type_name', o.order_type_name,
             'total', coalesce(f.total, 0), 'paid', coalesce(f.paid, 0), 'pending', coalesce(f.pending, 0), 'pay_status', coalesce(f.pay_status, 'unpaid'),
             'full_paid_at', f.full_paid_at, 'full_paid_by_name', coalesce(f.full_paid_by_name, ''),
             'adv_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                     from payments p where p.order_id = o.id and p.kind = 'advance' and p.status <> 'rejected'), ''),
             'full_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                      from payments p where p.order_id = o.id and p.kind = 'full' and p.status <> 'rejected'), ''),
             'waiting', (select count(*) from payments p where p.order_id = o.id and p.status = 'pending')) r,
           case when p_view = 'completed' then extract(epoch from now() - coalesce(f.full_paid_at, now())) else extract(epoch from coalesce(o.delivery_date, now()::date)::timestamp) end r_sort
      from orders o left join order_finance f on f.order_id = o.id
     where o.status in ('submitted', 'approved')
       and case when p_view = 'completed' then coalesce(f.pay_status, '') = 'full' else coalesce(f.pay_status, 'unpaid') <> 'full' end
       and (coalesce(p_search, '') = '' or concat_ws(' ', o.order_number, o.order_name, o.customer, o.customer_number, o.coordinator) ilike '%' || p_search || '%')
     order by r_sort
     limit least(greatest(coalesce(p_limit, 300), 1), 1000)
  ) q
$$;
