-- PromoSys v0.6.1
--  * declined orders (Order Clerk or Finance) do not count for the customer
--  * invoice numbers: set automatically; only Finance, the Owners and the Admin can type or change one
--  * orders.print_methods: the printing methods of the sheet (Design / Printing / Pressing see the sublimation orders)

-- ---------------------------------------------------------------- printing methods of an order
alter table orders add column if not exists print_methods text not null default '';

create or replace function _sheet_print_methods(p_sheet jsonb) returns text
language sql immutable as $$
  select lower(coalesce((select string_agg(x, ' | ')
                           from jsonb_array_elements_text(case when jsonb_typeof(p_sheet->'printMethods') = 'array'
                                                               then p_sheet->'printMethods' else '[]'::jsonb end) x), ''))
$$;

create or replace function _orders_print_methods() returns trigger
language plpgsql as $$
begin
  if new.sheet is not null then new.print_methods := _sheet_print_methods(new.sheet); end if;   -- an archived sheet keeps the last value
  return new;
end $$;

drop trigger if exists orders_print_methods on orders;
create trigger orders_print_methods before insert or update of sheet on orders
  for each row execute function _orders_print_methods();

update orders set print_methods = _sheet_print_methods(sheet) where sheet is not null;

-- ---------------------------------------------------------------- the customer's orders: declined ones are left out
create or replace function customer_orders(p_customer text)
returns table(order_id uuid, order_number text, order_name text, status text, production_status text, delivery_date date,
              approved_at timestamptz, total numeric, paid numeric, pending numeric, pay_status text, waiting numeric)
language plpgsql stable security definer set search_path to 'public' as $$
begin
  if not can_reports() then raise exception 'Payment details are for the Owners, Finance and the Admin.'; end if;
  return query
  select o.id, o.order_number, o.order_name, o.status, o.production_status, o.delivery_date, o.approved_at,
         coalesce(f.total, 0), coalesce(f.paid, 0), coalesce(f.pending, 0), coalesce(f.pay_status, 'unpaid'),
         coalesce((select sum(p.amount) from payments p where p.order_id = o.id and p.status = 'pending'), 0)
    from orders o left join order_finance f on f.order_id = o.id
   where o.status not in ('draft', 'declined')
     and lower(regexp_replace(trim(o.customer), '\s+', ' ', 'g')) = lower(regexp_replace(trim(coalesce(p_customer, '')), '\s+', ' ', 'g'))
   order by coalesce(o.approved_at, o.created_at) desc
   limit 500;
end $$;

-- ---------------------------------------------------------------- payments: automatic invoice numbers
create or replace function add_payment(p_order uuid, p_client_key uuid, p_amount numeric, p_paid_on date, p_reference text, p_note text,
                                       p_kind text default null)
returns payments language plpgsql security definer set search_path to 'public' as $$
declare v_me profiles; o orders; p payments; f order_finance; v_kind text; v_dup payments;
        v_typed boolean := can_reports() and coalesce(trim(p_reference), '') <> '';
        v_ref text; v_try int := 0;
begin
  v_me := me();
  if v_me.id is null or not v_me.active then raise exception 'Sign in again.'; end if;
  select * into p from payments where client_key = p_client_key;
  if p.id is not null then return p; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null then raise exception 'Order not found.'; end if;
  if not (is_admin() or is_clerk() or (is_marketing() and o.created_by = v_me.id)) then
    raise exception 'Only Marketing (for their orders), the Order Clerk or the Admin can add payments.';
  end if;
  if o.status = 'declined' then raise exception 'This order was declined - correct it and send it again before adding payments.'; end if;
  if coalesce(p_amount, 0) <= 0 then raise exception 'Enter the payment amount.'; end if;
  if p_paid_on is null or p_paid_on > current_date + 1 or p_paid_on < current_date - 730 then raise exception 'Check the payment date.'; end if;
  -- only Finance, the Owners and the Admin type invoice numbers; everyone else gets the next number
  v_ref := case when v_typed then left(trim(p_reference), 80) else coalesce(next_invoice_no(), '') end;
  select * into v_dup from payments
   where order_id = p_order and status <> 'rejected' and amount = round(p_amount, 2) and paid_on = p_paid_on
     and created_by = v_me.id and created_at > now() - interval '10 minutes'
   limit 1;
  if v_dup.id is not null then
    raise exception 'This looks like payment #% again (same amount and date). Check the list before adding it twice.', v_dup.payment_no;
  end if;
  f := _pay_recompute(p_order);
  v_kind := case when p_kind in ('advance', 'full') then p_kind
                 when f.total > 0 and f.paid + f.pending + round(p_amount, 2) >= f.total then 'full' else 'advance' end;
  loop
    begin
      insert into payments (order_id, kind, amount, paid_on, reference, note, client_key, created_by, created_by_name)
      values (p_order, v_kind, round(p_amount, 2), p_paid_on, v_ref, left(coalesce(trim(p_note), ''), 1000),
              p_client_key, v_me.id, v_me.display_name)
      returning * into p;
      exit;
    exception when raise_exception then
      -- someone took the same automatic number a moment ago: take the next one
      if v_typed or v_try >= 5 or sqlerrm not like 'Invoice No.%' then raise; end if;
      v_try := v_try + 1;
      v_ref := coalesce(next_invoice_no(), '');
    end;
  end loop;
  perform _pay_recompute(p_order);
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'payment', 'Payment #' || p.payment_no || ' (' || upper(case when v_kind = 'full' then 'full' else 'adv' end) || ') Rs '
          || to_char(p.amount, 'FM999,999,999,990.00') || ' added'
          || case when p.reference <> '' then ' - invoice ' || p.reference else '' end || ' - waiting for Finance',
          v_me.id, v_me.display_name);
  update orders set activity_at = now() where id = p_order;
  return p;
end $$;

-- Finance / Owners / Admin: change the invoice number of a payment
create or replace function set_payment_invoice(p_id uuid, p_reference text)
returns payments language plpgsql security definer set search_path to 'public' as $$
declare v_me profiles; p payments; v_old text;
begin
  v_me := me();
  if v_me.id is null or not can_reports() then raise exception 'Only Finance, the Owners or the Admin can change invoice numbers.'; end if;
  select * into p from payments where id = p_id for update;
  if p.id is null then raise exception 'Payment not found.'; end if;
  v_old := p.reference;
  update payments set reference = left(coalesce(trim(p_reference), ''), 80) where id = p_id returning * into p;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p.order_id, 'payment', 'Payment #' || p.payment_no || ': invoice number ' || coalesce(nullif(v_old, ''), '(none)') || ' → '
          || coalesce(nullif(p.reference, ''), '(none)') || ' by ' || v_me.display_name, v_me.id, v_me.display_name);
  return p;
end $$;

revoke all on function set_payment_invoice(uuid, text) from public, anon;
grant execute on function set_payment_invoice(uuid, text) to authenticated;
revoke all on function add_payment(uuid, uuid, numeric, date, text, text, text) from public, anon;
grant execute on function add_payment(uuid, uuid, numeric, date, text, text, text) to authenticated;
revoke all on function customer_orders(text) from public, anon;
grant execute on function customer_orders(text) to authenticated;
revoke all on function _sheet_print_methods(jsonb) from public, anon;
revoke all on function _orders_print_methods() from public, anon;
