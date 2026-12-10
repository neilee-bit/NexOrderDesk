-- PromoSys v0.6.11
-- 1. KIDS (L/S) sizes: the PAYS line "kidsLong" is accepted by save_pricing.
-- 2. One order number = one order: the Order Clerk cannot approve / submit an order with a number another order (sent or
--    in production) already has. order_number_owner() tells the app which order has it, so it can ask for another number.

do $$
declare d text;
begin
  d := pg_get_functiondef('public.save_pricing'::regproc);
  if position('''kidsLong''' in d) = 0 then
    d := replace(d, '''kids'', ''ps''', '''kids'', ''kidsLong'', ''ps''');
    execute d;
  end if;

  foreach d in array array[pg_get_functiondef('public.approve_order'::regproc), pg_get_functiondef('public.update_approved_order'::regproc)] loop
    if position('used before for this order' in d) = 0 then
      d := replace(d, 'x.status = ''approved'' and lower(x.order_number) = lower(o.order_number)',
                      'x.status in (''approved'', ''submitted'') and lower(trim(x.order_number)) = lower(trim(o.order_number))');
      d := replace(d, 'raise exception ''Order number % is already used by another approved order.'', o.order_number;',
                      'raise exception ''Order number % is already used - it was used before for this order: %'', o.order_number, '
                      || '(select coalesce(nullif(x.order_name, ''''), ''(no name)'') || coalesce('' ('' || nullif(x.customer, '''') || '')'', '''') '
                      || 'from orders x where x.id <> o.id and x.status in (''approved'', ''submitted'') and lower(trim(x.order_number)) = lower(trim(o.order_number)) limit 1);');
      execute d;
    end if;
  end loop;
end $$;

-- which order already has this number (sent or in production), or null
create or replace function order_number_owner(p_number text, p_except uuid default null)
returns jsonb language sql stable security definer set search_path = public as $$
  select jsonb_build_object('id', x.id, 'order_number', x.order_number, 'order_name', x.order_name, 'customer', x.customer,
                            'status', x.status, 'at', coalesce(x.approved_at, x.submitted_at, x.created_at))
    from orders x
   where exists (select 1 from profiles where id = auth.uid() and active)
     and coalesce(trim(p_number), '') <> ''
     and lower(trim(x.order_number)) = lower(trim(p_number))
     and x.status in ('submitted', 'approved')
     and (p_except is null or x.id <> p_except)
   order by coalesce(x.approved_at, x.submitted_at, x.created_at) desc
   limit 1
$$;
revoke all on function order_number_owner(text, uuid) from public, anon;
grant execute on function order_number_owner(text, uuid) to authenticated;
