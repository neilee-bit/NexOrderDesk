-- PromoSys v0.4 - PAYS pricing, payments with Finance verification, customers, order numbers.
-- Additive only: existing orders, prices, advance sheets, users and permissions are kept.

-- ============================================================================ helpers
create or replace function _num(p text) returns numeric language sql immutable as $$
  select case when coalesce(p, '') ~ '^\s*-?[0-9]+(\.[0-9]+)?\s*$' then trim(p)::numeric else 0 end
$$;

-- quantity of a size group on a sheet (only rows that are switched on) - the same groups the app shows on PAYS
create or replace function _size_qty(p_sheet jsonb, p_key text) returns int language sql immutable as $$
  select case
    when p_sheet is null or jsonb_typeof(p_sheet) <> 'object' then 0
    when p_key = 'flags' then coalesce((select sum(_num(x->>'q'))
          from jsonb_array_elements(case when jsonb_typeof(p_sheet->'flagSizes') = 'array' then p_sheet->'flagSizes' else '[]'::jsonb end) x), 0)
    else coalesce((select sum(_num(x->>'q'))
          from jsonb_array_elements(case when jsonb_typeof(p_sheet->'sizes'->p_key) = 'array' then p_sheet->'sizes'->p_key else '[]'::jsonb end) x
         where coalesce((x->>'a')::boolean, false)), 0)
  end::int
$$;

-- ============================================================================ PAYS pricing + payment summary
alter table order_finance
  add column if not exists pricing jsonb not null default '{}'::jsonb,      -- {lines:[{key,label,unit,qty}], discount, extra}
  add column if not exists total numeric(14,2) not null default 0,         -- order total (quantities always from the sheet)
  add column if not exists paid numeric(14,2) not null default 0,          -- payments approved by Finance
  add column if not exists pending numeric(14,2) not null default 0,       -- payments waiting for Finance
  add column if not exists pay_status text not null default 'unpaid',
  add column if not exists full_paid_at timestamptz,
  add column if not exists full_paid_by_name text not null default '';
do $$ begin
  alter table order_finance add constraint order_finance_pay_status check (pay_status in ('unpaid', 'partial', 'full'));
exception when duplicate_object then null; end $$;
create index if not exists order_finance_pay on order_finance (pay_status, total);

-- small picture of the order for the payment cards (hash of the first picture on the sheet)
alter table orders add column if not exists preview text not null default '';

create or replace function _sheet_preview(p_sheet jsonb) returns text language plpgsql immutable as $$
declare k text; v text;
begin
  if p_sheet is null or jsonb_typeof(p_sheet) <> 'object' then return ''; end if;
  foreach k in array array['frontImages', 'backImages', 'workspace', 'back'] loop
    if jsonb_typeof(p_sheet->k) = 'array' then
      select x->>'img' into v from jsonb_array_elements(p_sheet->k) x where x->>'k' = 'image' and coalesce(x->>'img', '') <> '' limit 1;
      if v is not null then return v; end if;
    end if;
  end loop;
  return '';
end $$;

create or replace function _orders_preview() returns trigger language plpgsql as $$
begin
  if tg_op = 'INSERT' or new.sheet is distinct from old.sheet then
    if not (coalesce(new.sheet, '{}'::jsonb) ? 'archived') then new.preview := _sheet_preview(new.sheet); end if;
  end if;
  return new;
end $$;
drop trigger if exists orders_preview on orders;
create trigger orders_preview before insert or update of sheet on orders for each row execute function _orders_preview();
update orders set preview = _sheet_preview(sheet) where preview = '' and not (coalesce(sheet, '{}'::jsonb) ? 'archived');

-- total of the PAYS lines: quantity x unit price per size group, - discount + extra. Old orders without lines: their price text.
create or replace function _pricing_total(p_pricing jsonb, p_sheet jsonb, p_price text) returns numeric language sql immutable as $$
  select case
    when jsonb_typeof(p_pricing->'lines') = 'array' and jsonb_array_length(p_pricing->'lines') > 0 then
      greatest(0, round(coalesce((select sum(round(
                  case when l->>'key' = 'manual' then _num(l->>'qty') else _size_qty(p_sheet, l->>'key') end * _num(l->>'unit'), 2))
               from jsonb_array_elements(p_pricing->'lines') l), 0)
           - _num(p_pricing->>'discount') + _num(p_pricing->>'extra'), 2))
    else round(_num(regexp_replace(coalesce(p_price, ''), '[^0-9.]', '', 'g')), 2)
  end
$$;

-- ============================================================================ payments
create sequence if not exists payment_no_seq start 1001;
create table if not exists payments (
  id uuid primary key default gen_random_uuid(),
  payment_no bigint not null unique default nextval('payment_no_seq'),
  order_id uuid not null references orders(id) on delete cascade,
  kind text not null check (kind in ('advance', 'full')),
  amount numeric(14,2) not null check (amount > 0 and amount < 100000000),
  paid_on date not null default current_date,
  reference text not null default '' check (length(reference) <= 80),
  note text not null default '' check (length(note) <= 1000),
  files jsonb not null default '[]'::jsonb,
  status text not null default 'pending' check (status in ('pending', 'approved', 'rejected')),
  client_key uuid unique,
  created_by uuid references profiles(id) on delete set null,
  created_by_name text not null default '',
  created_at timestamptz not null default now(),
  reviewed_by uuid references profiles(id) on delete set null,
  reviewed_by_name text not null default '',
  reviewed_at timestamptz,
  review_note text not null default ''
);
alter sequence payment_no_seq owned by payments.payment_no;
create index if not exists payments_order on payments (order_id, created_at);
create index if not exists payments_pending on payments (created_at) where status = 'pending';
create index if not exists payments_recent on payments (created_at desc);
alter table payments enable row level security;
drop policy if exists payments_read on payments;
create policy payments_read on payments for select using (
  is_admin() or is_clerk() or can_finance()
  or exists (select 1 from orders o where o.id = payments.order_id and o.created_by = auth.uid()));
grant select on payments to authenticated;

-- Finance sees every sent order (also the Order Clerk's own) and its history
drop policy if exists orders_read on orders;
create policy orders_read on orders for select using (
  is_admin() or (is_clerk() and status <> 'draft') or (created_by = auth.uid() and can_view_sheets())
  or (can_view_progress() and status = 'approved') or (can_view_declined() and declined_at is not null)
  or (can_view_history() and status <> 'draft') or (can_finance() and status <> 'draft'));
drop policy if exists order_events_read on order_events;
create policy order_events_read on order_events for select using (
  is_admin() or is_clerk() or can_finance() or for_user = auth.uid()
  or exists (select 1 from orders o where o.id = order_events.order_id and o.created_by = auth.uid()));

-- totals, paid / pending sums and the payment status of one order (called after every change)
create or replace function _pay_recompute(p_order uuid) returns order_finance
language plpgsql security definer set search_path = public as $$
declare f order_finance; o orders; v_total numeric; v_paid numeric; v_pending numeric; v_status text; v_last text;
begin
  select * into o from orders where id = p_order;
  if o.id is null then return null; end if;
  insert into order_finance (order_id) values (p_order) on conflict (order_id) do nothing;
  select * into f from order_finance where order_id = p_order for update;
  v_total := _pricing_total(f.pricing, o.sheet, f.price);
  if coalesce(o.sheet, '{}'::jsonb) ? 'archived' then v_total := f.total; end if;      -- the sheet lives on the server: keep the last total
  select coalesce(sum(amount) filter (where status = 'approved'), 0), coalesce(sum(amount) filter (where status = 'pending'), 0)
    into v_paid, v_pending from payments where order_id = p_order;
  v_status := case when v_total > 0 and v_paid >= v_total then 'full' when v_paid > 0 then 'partial' else 'unpaid' end;
  if v_status = 'full' and f.pay_status <> 'full' then
    select reviewed_by_name into v_last from payments where order_id = p_order and status = 'approved' order by reviewed_at desc nulls last limit 1;
    insert into order_events (order_id, kind, message, actor_name, for_user)
    values (p_order, 'full_paid', 'FULL PAYMENT COMPLETED - ' || coalesce(nullif(o.order_number, ''), o.order_name), coalesce(v_last, 'Finance'), o.created_by);
  end if;
  update order_finance set total = v_total, paid = v_paid, pending = v_pending, pay_status = v_status,
         full_paid_at = case when v_status = 'full' then coalesce(f.full_paid_at, now()) end,
         full_paid_by_name = case when v_status = 'full' then coalesce(v_last, f.full_paid_by_name) else '' end
   where order_id = p_order returning * into f;
  return f;
end $$;

-- the sheet changed (Order Clerk corrected quantities ...): the PAYS total follows the real quantities
create or replace function _orders_pay_sync() returns trigger language plpgsql security definer set search_path = public as $$
begin
  if exists (select 1 from order_finance where order_id = new.id) then perform _pay_recompute(new.id); end if;
  return null;
end $$;
drop trigger if exists orders_pay_sync on orders;
create trigger orders_pay_sync after update of sheet on orders for each row execute function _orders_pay_sync();

-- Marketing saves the PAYS prices with the order (the quantities always come from the sheet)
create or replace function save_pricing(p_order uuid, p_pricing jsonb) returns order_finance
language plpgsql security definer set search_path = public as $$
declare o orders; v_lines jsonb;
begin
  select * into o from orders where id = p_order;
  if o.id is null then raise exception 'Order not found.'; end if;
  if not (is_admin() or (is_marketing() and o.created_by = auth.uid())) then raise exception 'Only Marketing can change the prices of their order.'; end if;
  if o.status = 'approved' and not is_admin() then raise exception 'The order is approved - only the Admin can change its prices now.'; end if;
  select coalesce(jsonb_agg(jsonb_build_object(
           'key', left(l->>'key', 20), 'label', left(coalesce(l->>'label', ''), 40),
           'unit', round(greatest(0, _num(l->>'unit')), 2), 'qty', greatest(0, _num(l->>'qty'))::int)), '[]'::jsonb)
    into v_lines
    from jsonb_array_elements(case when jsonb_typeof(p_pricing->'lines') = 'array' then p_pricing->'lines' else '[]'::jsonb end) l
   where l->>'key' in ('adultShort', 'adultLong', 'kids', 'ps', 'bottom', 'optional', 'flags', 'manual');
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

-- a payment (advance or full) with its slip; Finance verifies it. Same client_key twice = the same payment (no duplicates).
create or replace function add_payment(p_order uuid, p_client_key uuid, p_amount numeric, p_paid_on date, p_reference text,
                                       p_note text, p_kind text default null) returns payments
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; p payments; f order_finance; v_kind text; v_dup payments;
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
  if coalesce(p_amount, 0) <= 0 then raise exception 'Enter the payment amount.'; end if;
  if p_paid_on is null or p_paid_on > current_date + 1 or p_paid_on < current_date - 730 then raise exception 'Check the payment date.'; end if;
  select * into v_dup from payments
   where order_id = p_order and status <> 'rejected' and amount = round(p_amount, 2) and paid_on = p_paid_on
     and (coalesce(trim(p_reference), '') <> '' and lower(reference) = lower(trim(p_reference))
          or coalesce(trim(p_reference), '') = '' and created_by = v_me.id and created_at > now() - interval '10 minutes')
   limit 1;
  if v_dup.id is not null then
    raise exception 'This looks like payment #% again (same amount and date). Check the list before adding it twice.', v_dup.payment_no;
  end if;
  f := _pay_recompute(p_order);
  v_kind := case when p_kind in ('advance', 'full') then p_kind
                 when f.total > 0 and f.paid + f.pending + round(p_amount, 2) >= f.total then 'full' else 'advance' end;
  insert into payments (order_id, kind, amount, paid_on, reference, note, client_key, created_by, created_by_name)
  values (p_order, v_kind, round(p_amount, 2), p_paid_on, left(coalesce(trim(p_reference), ''), 80), left(coalesce(trim(p_note), ''), 1000),
          p_client_key, v_me.id, v_me.display_name)
  returning * into p;
  perform _pay_recompute(p_order);
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'payment', 'Payment #' || p.payment_no || ' (' || upper(case when v_kind = 'full' then 'full' else 'adv' end) || ') Rs '
          || to_char(p.amount, 'FM999,999,999,990.00') || ' added - waiting for Finance', v_me.id, v_me.display_name);
  update orders set activity_at = now() where id = p_order;
  return p;
end $$;

create or replace function set_payment_files(p_id uuid, p_files jsonb) returns payments
language plpgsql security definer set search_path = public as $$
declare p payments;
begin
  select * into p from payments where id = p_id for update;
  if p.id is null then raise exception 'Payment not found.'; end if;
  if not (is_admin() or p.created_by = auth.uid()) then raise exception 'Only the person who added the payment can attach its slips.'; end if;
  if p.status <> 'pending' and not is_admin() then raise exception 'Finance has checked this payment already.'; end if;
  if jsonb_typeof(p_files) <> 'array' or jsonb_array_length(p_files) > 20 then raise exception 'Up to 20 files per payment.'; end if;
  update payments set files = p_files where id = p_id returning * into p;
  return p;
end $$;

-- Finance: approve / reject one payment (Marketing can never verify their own payments)
create or replace function review_payment(p_id uuid, p_ok boolean, p_note text) returns payments
language plpgsql security definer set search_path = public as $$
declare v_me profiles; p payments; o orders;
begin
  v_me := me();
  if v_me.id is null or not can_finance() then raise exception 'Only Finance Checking can verify payments.'; end if;
  select * into p from payments where id = p_id for update;
  if p.id is null then raise exception 'Payment not found (it may have been deleted).'; end if;
  if p.status <> 'pending' then raise exception 'Payment #% was already %.', p.payment_no, p.status; end if;
  if not p_ok and coalesce(trim(p_note), '') = '' then raise exception 'Write the reason, so Marketing can correct the payment.'; end if;
  update payments set status = case when p_ok then 'approved' else 'rejected' end, reviewed_by = v_me.id,
         reviewed_by_name = v_me.display_name, reviewed_at = now(), review_note = left(coalesce(trim(p_note), ''), 1000)
   where id = p_id returning * into p;
  select * into o from orders where id = p.order_id;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (p.order_id, case when p_ok then 'payment_ok' else 'payment_rejected' end,
          'Payment #' || p.payment_no || ' Rs ' || to_char(p.amount, 'FM999,999,999,990.00') ||
          case when p_ok then ' verified by ' || v_me.display_name else ' rejected by Finance: ' || trim(p_note) end,
          v_me.id, v_me.display_name, p.created_by);
  perform _pay_recompute(p.order_id);
  return p;
end $$;

-- delete: the person who added it while Finance has not checked it, or the Admin (any). Returns the files to remove.
create or replace function delete_payment(p_id uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
declare p payments;
begin
  select * into p from payments where id = p_id for update;
  if p.id is null then raise exception 'Payment not found (it may have been deleted).'; end if;
  if not (is_admin() or (p.created_by = auth.uid() and p.status in ('pending', 'rejected'))) then
    raise exception 'Only the Admin can delete a payment Finance has verified.';
  end if;
  delete from payments where id = p_id;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p.order_id, 'payment_deleted', 'Payment #' || p.payment_no || ' Rs ' || to_char(p.amount, 'FM999,999,999,990.00') || ' deleted',
          auth.uid(), coalesce((select display_name from profiles where id = auth.uid()), ''));
  perform _pay_recompute(p.order_id);
  return jsonb_build_object('payment_no', p.payment_no, 'files', p.files);
end $$;

-- FIN. OK of an order also verifies the advance payments that came with it
create or replace function _finance_ok_payments() returns trigger language plpgsql security definer set search_path = public as $$
begin
  if new.finance_status = 'approved' and old.finance_status is distinct from 'approved' then
    update payments set status = 'approved', reviewed_by = new.finance_by, reviewed_by_name = new.finance_by_name, reviewed_at = now(),
           review_note = 'Checked with the order (FIN. OK)'
     where order_id = new.id and status = 'pending';
    perform _pay_recompute(new.id);
  end if;
  return null;
end $$;
drop trigger if exists orders_finance_ok_payments on orders;
create trigger orders_finance_ok_payments after update of finance_status on orders for each row execute function _finance_ok_payments();

-- ============================================================================ lists for Payment Management (RLS applies: security invoker)
create or replace function payment_orders(p_view text, p_search text default '', p_limit int default 300) returns jsonb
language sql stable set search_path = public as $$
  select coalesce(jsonb_agg(r order by r_sort), '[]'::jsonb) from (
    select jsonb_build_object(
             'id', o.id, 'order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer,
             'customer_number', o.customer_number, 'coordinator', o.coordinator, 'delivery_date', o.delivery_date,
             'status', o.status, 'production_status', o.production_status, 'current_stage', o.current_stage,
             'completed_at', o.completed_at, 'preview', o.preview, 'created_at', o.created_at, 'order_type_name', o.order_type_name,
             'total', f.total, 'paid', f.paid, 'pending', f.pending, 'pay_status', f.pay_status,
             'full_paid_at', f.full_paid_at, 'full_paid_by_name', f.full_paid_by_name,
             'adv_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                     from payments p where p.order_id = o.id and p.kind = 'advance' and p.status <> 'rejected'), ''),
             'full_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                      from payments p where p.order_id = o.id and p.kind = 'full' and p.status <> 'rejected'), ''),
             'waiting', (select count(*) from payments p where p.order_id = o.id and p.status = 'pending')) r,
           case when p_view = 'completed' then extract(epoch from now() - coalesce(f.full_paid_at, now())) else extract(epoch from coalesce(o.delivery_date, now()::date)::timestamp) end r_sort
      from order_finance f join orders o on o.id = f.order_id
     where o.status in ('submitted', 'approved')
       and case when p_view = 'completed' then f.pay_status = 'full' else f.pay_status <> 'full' and f.total > 0 end
       and (coalesce(p_search, '') = '' or concat_ws(' ', o.order_number, o.order_name, o.customer, o.customer_number, o.coordinator) ilike '%' || p_search || '%')
     order by r_sort
     limit least(greatest(coalesce(p_limit, 300), 1), 1000)
  ) q
$$;

create or replace function payment_history(p_search text default '', p_limit int default 300) returns jsonb
language sql stable set search_path = public as $$
  select coalesce(jsonb_agg(r order by created_at desc), '[]'::jsonb) from (
    select to_jsonb(p) || jsonb_build_object('order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer,
             'coordinator', o.coordinator, 'finance_status', o.finance_status) r, p.created_at
      from payments p join orders o on o.id = p.order_id
     where coalesce(p_search, '') = ''
        or concat_ws(' ', o.order_number, o.order_name, o.customer, o.customer_number, p.payment_no::text, p.reference,
                     to_char(p.paid_on, 'YYYY-MM-DD'), to_char(p.paid_on, 'DD-Mon-YY')) ilike '%' || p_search || '%'
     order by p.created_at desc
     limit least(greatest(coalesce(p_limit, 300), 1), 2000)
  ) q
$$;

-- Finance queue: payments to verify (those of orders still waiting for FIN. OK are checked with the order)
create or replace function payments_to_verify() returns jsonb
language sql stable set search_path = public as $$
  select coalesce(jsonb_agg(to_jsonb(p) || jsonb_build_object('order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer,
           'coordinator', o.coordinator, 'total', f.total, 'paid', f.paid, 'pending', f.pending) order by p.created_at), '[]'::jsonb)
    from payments p join orders o on o.id = p.order_id left join order_finance f on f.order_id = o.id
   where p.status = 'pending' and not (o.status = 'submitted' and o.finance_status = 'pending')
$$;

grant execute on function payment_orders(text, text, int), payment_history(text, int), payments_to_verify(),
  add_payment(uuid, uuid, numeric, date, text, text, text), set_payment_files(uuid, jsonb), review_payment(uuid, boolean, text),
  delete_payment(uuid), save_pricing(uuid, jsonb) to authenticated;
revoke execute on function _pay_recompute(uuid) from public, anon, authenticated;

-- ============================================================================ customers (name + phone, suggestions everywhere)
create table if not exists customers (
  id uuid primary key default gen_random_uuid(),
  name text not null check (length(trim(name)) between 1 and 120),
  phone text not null default '' check (length(phone) <= 40),
  name_key text generated always as (lower(regexp_replace(trim(name), '\s+', ' ', 'g'))) stored unique,
  created_by uuid references profiles(id) on delete set null,
  created_by_name text not null default '',
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
alter table customers enable row level security;
drop policy if exists customers_read on customers;
create policy customers_read on customers for select using (is_admin() or can_view_sheets() or can_finance());
grant select on customers to authenticated;

create or replace function register_customer(p_name text, p_phone text) returns customers
language plpgsql security definer set search_path = public as $$
declare v_me profiles; c customers; v_name text := regexp_replace(trim(coalesce(p_name, '')), '\s+', ' ', 'g');
begin
  v_me := me();
  if v_me.id is null or not (is_admin() or is_marketing() or is_clerk() or can_finance()) then raise exception 'Not allowed to register customers.'; end if;
  if v_name = '' then raise exception 'Enter the customer name.'; end if;
  select * into c from customers where name_key = lower(v_name);
  if c.id is not null then
    if c.phone = '' and coalesce(trim(p_phone), '') <> '' then
      update customers set phone = left(trim(p_phone), 40), updated_at = now() where id = c.id returning * into c;
    end if;
    return c;                                     -- already registered: never overwritten by others (Admin corrects it)
  end if;
  insert into customers (name, phone, created_by, created_by_name)
  values (left(v_name, 120), left(coalesce(trim(p_phone), ''), 40), v_me.id, v_me.display_name) returning * into c;
  return c;
end $$;

create or replace function admin_save_customer(p_id uuid, p_name text, p_phone text) returns customers
language plpgsql security definer set search_path = public as $$
declare c customers; v_name text := regexp_replace(trim(coalesce(p_name, '')), '\s+', ' ', 'g');
begin
  if not is_admin() then raise exception 'Only the Admin can correct customers.'; end if;
  if v_name = '' then raise exception 'Enter the customer name.'; end if;
  if exists (select 1 from customers where name_key = lower(v_name) and id is distinct from p_id) then
    raise exception 'A customer named "%" is registered already.', v_name;
  end if;
  if p_id is null then
    insert into customers (name, phone, created_by, created_by_name) values (left(v_name, 120), left(coalesce(trim(p_phone), ''), 40), auth.uid(), 'Admin') returning * into c;
  else
    update customers set name = left(v_name, 120), phone = left(coalesce(trim(p_phone), ''), 40), updated_at = now() where id = p_id returning * into c;
  end if;
  return c;
end $$;

create or replace function admin_delete_customer(p_id uuid) returns void
language plpgsql security definer set search_path = public as $$
begin
  if not is_admin() then raise exception 'Only the Admin can delete customers.'; end if;
  delete from customers where id = p_id;
end $$;
grant execute on function register_customer(text, text), admin_save_customer(uuid, text, text), admin_delete_customer(uuid) to authenticated;

-- ============================================================================ order numbers: suggestion in the last used format, never twice
create or replace function next_order_number() returns text
language plpgsql stable security definer set search_path = public as $$
declare v_last text; v_pre text; v_digits text; v_suf text; v_n bigint; v_len int; v_try text; i int := 0;
begin
  if not (is_clerk() or is_admin()) then return ''; end if;
  select order_number into v_last from orders where status = 'approved' and coalesce(order_number, '') <> ''
   order by approved_at desc nulls last limit 1;
  if v_last is null or v_last !~ '[0-9]' then return (select suggest_order_number())::text; end if;
  v_pre := substring(v_last from '^(.*?)[0-9]+[^0-9]*$');
  v_digits := substring(v_last from '([0-9]+)[^0-9]*$');
  v_suf := substring(v_last from '[0-9]+([^0-9]*)$');
  v_len := length(v_digits);
  -- the highest number issued in this format (not only the last one)
  select coalesce(max(substring(order_number from '([0-9]+)[^0-9]*$')::numeric), v_digits::numeric)::bigint into v_n
    from orders where status = 'approved' and length(order_number) < 40
     and order_number ~ ('^' || regexp_replace(v_pre, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '[0-9]+' || regexp_replace(v_suf, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '$');
  loop
    v_n := v_n + 1; i := i + 1;
    v_try := v_pre || lpad(v_n::text, v_len, '0') || v_suf;
    exit when i > 500 or not exists (select 1 from orders where lower(order_number) = lower(v_try) and status <> 'draft');
  end loop;
  return v_try;
end $$;
grant execute on function next_order_number() to authenticated;

-- two Order Clerks can never approve the same number (the database refuses the second one)
create unique index if not exists orders_number_unique on orders (lower(order_number)) where status = 'approved' and order_number <> '';

-- ============================================================================ Admin delete also removes payment slips
create or replace function admin_delete_order(p_id uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_files jsonb;
begin
  v_me := me();
  if v_me.id is null or not v_me.is_admin or not v_me.active then raise exception 'Only the Admin can delete orders.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null then raise exception 'Order not found (it may be deleted already).'; end if;
  select coalesce(jsonb_agg(f), '[]'::jsonb) into v_files from (
    select jsonb_build_object('bucket', 'documents', 'path', d.storage_path) f from documents d where d.order_id = p_id
    union all
    select jsonb_build_object('bucket', 'documents', 'path', o.pdf_path) where coalesce(o.pdf_path, '') <> ''
    union all
    select jsonb_build_object('bucket', 'attachments', 'path', x->>'path')
      from order_finance fi, jsonb_array_elements(case when jsonb_typeof(fi.advance->'files') = 'array' then fi.advance->'files' else '[]'::jsonb end) x
     where fi.order_id = p_id and coalesce(x->>'path', '') <> ''
    union all
    select jsonb_build_object('bucket', 'attachments', 'path', x->>'path')
      from payments p, jsonb_array_elements(case when jsonb_typeof(p.files) = 'array' then p.files else '[]'::jsonb end) x
     where p.order_id = p_id and coalesce(x->>'path', '') <> ''
  ) q;
  delete from orders where id = p_id;
  return jsonb_build_object('order_number', o.order_number, 'order_name', o.order_name, 'files', v_files);
end $$;

-- the summary of every order that already has a price
select _pay_recompute(order_id) from order_finance;
