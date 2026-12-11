-- PromoSys v0.6.14: Financial Reports and invoices from Payment Management.
--
-- order_invoices        an invoice issued for an order (Payments → right-click → Generate invoice), printed on the
--                       quotation letterheads. Its number comes from the same financial invoice series as the payments
--                       (next_invoice_no) and is never used twice. Issuing an invoice does NOT add a payment or mark the
--                       order as paid.
-- save_order_invoice()  Finance / the Admin issue or correct an order's invoice (checked here, not only in the app).
-- fin_report(from, to)  the financial rows of every order (prices, discount, additional charges, paid, waiting,
--                       balance, the invoice, the payments with their slips) for Financial Reports and Matching.
--                       Finance, the Owners and the Admin only.
-- next_invoice_no()     also skips the numbers of issued invoices.

create table if not exists order_invoices (
  id uuid primary key default gen_random_uuid(),
  order_id uuid not null references orders(id) on delete cascade,
  invoice_no text not null check (length(invoice_no) between 1 and 40),
  letterhead text not null default 'pro',
  issue_date date not null default current_date,
  customer text not null default '',
  customer_phone text not null default '',
  customer_address text not null default '',
  title text not null default '',
  items jsonb not null default '[]'::jsonb,
  discount numeric(14,2) not null default 0,
  extra numeric(14,2) not null default 0,
  total numeric(14,2) not null default 0,
  notes text not null default '',
  created_by uuid default auth.uid(),
  created_by_name text not null default '',
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  constraint order_invoices_items_size check (octet_length(items::text) <= 100000),
  constraint order_invoices_notes_len check (length(notes) <= 4000)
);
create unique index if not exists order_invoices_no_once on order_invoices (lower(invoice_no));
create unique index if not exists order_invoices_one_per_order on order_invoices (order_id);

alter table order_invoices enable row level security;
drop policy if exists order_invoices_read on order_invoices;
create policy order_invoices_read on order_invoices for select to authenticated using (is_admin() or can_finance() or is_owner());
revoke insert, update, delete on order_invoices from authenticated, anon;

-- ---------------------------------------------------------------------------- the next invoice number (payments + invoices)
create or replace function next_invoice_no() returns text
language plpgsql stable security definer set search_path = public as $$
declare v_last text; v_pre text; v_digits text; v_suf text; v_n bigint; v_try text; i int := 0;
begin
  select ref into v_last from (
    select reference as ref, created_at from payments where reference ~ '[0-9]'
    union all select invoice_no, created_at from order_invoices where invoice_no ~ '[0-9]'
  ) x order by created_at desc limit 1;
  if v_last is null then return ''; end if;
  v_pre := substring(v_last from '^(.*?)[0-9]+[^0-9]*$');
  v_digits := substring(v_last from '([0-9]+)[^0-9]*$');
  v_suf := substring(v_last from '[0-9]+([^0-9]*)$');
  select coalesce(max(substring(ref from '([0-9]+)[^0-9]*$')::numeric), v_digits::numeric)::bigint into v_n
    from (select reference as ref from payments union all select invoice_no from order_invoices) x
   where length(ref) < 40
     and ref ~ ('^' || regexp_replace(v_pre, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '[0-9]+' || regexp_replace(v_suf, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '$');
  loop
    v_n := v_n + 1; i := i + 1;
    v_try := v_pre || lpad(v_n::text, length(v_digits), '0') || v_suf;
    exit when i > 500 or (not exists (select 1 from payments where lower(reference) = lower(v_try) and status <> 'rejected')
                          and not exists (select 1 from order_invoices where lower(invoice_no) = lower(v_try)));
  end loop;
  return v_try;
end $$;
grant execute on function next_invoice_no() to authenticated;

-- a payment may not take the invoice number of another order's issued invoice
create or replace function _payments_invoice_once() returns trigger language plpgsql as $$
declare v payments; v_inv order_invoices;
begin
  if coalesce(new.reference, '') = '' or new.status = 'rejected' then return new; end if;
  select * into v from payments where lower(reference) = lower(new.reference) and status <> 'rejected' and id <> new.id limit 1;
  if v.id is not null then
    raise exception 'Invoice No. % is already used by payment #%.', new.reference, v.payment_no;
  end if;
  select * into v_inv from order_invoices where lower(invoice_no) = lower(new.reference) and order_id <> new.order_id limit 1;
  if v_inv.id is not null then
    raise exception 'Invoice No. % is already the invoice of another order.', new.reference;
  end if;
  return new;
end $$;

-- ---------------------------------------------------------------------------- issue / correct an order's invoice
create or replace function save_order_invoice(p_order_id uuid, p_invoice jsonb) returns order_invoices
language plpgsql security definer set search_path = public as $$
declare v_me profiles; v_no text; v_old order_invoices; r order_invoices; v_pay payments;
begin
  v_me := me();
  if v_me.id is null or not (coalesce(v_me.is_admin, false) or coalesce(v_me.can_finance_check, false)) then
    raise exception 'Only Finance or the Admin can issue invoices.';
  end if;
  if not exists (select 1 from orders where id = p_order_id) then raise exception 'The order was not found.'; end if;
  if jsonb_typeof(p_invoice) <> 'object' then raise exception 'The invoice is not valid.'; end if;
  v_no := btrim(coalesce(p_invoice->>'invoice_no', ''));
  if v_no = '' then raise exception 'Enter the invoice number.'; end if;
  if length(v_no) > 40 then raise exception 'The invoice number is too long.'; end if;
  select * into v_old from order_invoices where order_id = p_order_id;
  if exists (select 1 from order_invoices where lower(invoice_no) = lower(v_no) and order_id <> p_order_id) then
    raise exception 'Invoice No. % is already used by another invoice.', v_no;
  end if;
  select * into v_pay from payments where lower(reference) = lower(v_no) and status <> 'rejected' and order_id <> p_order_id limit 1;
  if v_pay.id is not null then
    raise exception 'Invoice No. % is already used by payment #% of another order.', v_no, v_pay.payment_no;
  end if;
  insert into order_invoices as oi (order_id, invoice_no, letterhead, issue_date, customer, customer_phone, customer_address, title, items, discount, extra, total, notes,
                                    created_by, created_by_name)
  values (p_order_id, v_no, coalesce(nullif(p_invoice->>'letterhead', ''), 'pro'), coalesce((p_invoice->>'issue_date')::date, current_date),
          left(coalesce(p_invoice->>'customer', ''), 200), left(coalesce(p_invoice->>'customer_phone', ''), 60), left(coalesce(p_invoice->>'customer_address', ''), 400),
          left(coalesce(p_invoice->>'title', ''), 200), coalesce(p_invoice->'items', '[]'::jsonb),
          greatest(0, coalesce((p_invoice->>'discount')::numeric, 0)), greatest(0, coalesce((p_invoice->>'extra')::numeric, 0)),
          greatest(0, coalesce((p_invoice->>'total')::numeric, 0)), left(coalesce(p_invoice->>'notes', ''), 4000), v_me.id, v_me.display_name)
  on conflict (order_id) do update set invoice_no = excluded.invoice_no, letterhead = excluded.letterhead, issue_date = excluded.issue_date,
          customer = excluded.customer, customer_phone = excluded.customer_phone, customer_address = excluded.customer_address, title = excluded.title,
          items = excluded.items, discount = excluded.discount, extra = excluded.extra, total = excluded.total, notes = excluded.notes, updated_at = now()
  returning * into r;
  return r;
end $$;

-- ---------------------------------------------------------------------------- Financial Reports / Matching
create or replace function fin_report(p_from date, p_to date) returns setof jsonb
language plpgsql stable security definer set search_path = public as $$
begin
  if not (is_admin() or can_finance() or is_owner()) then raise exception 'Financial reports are for Finance and the Admin.'; end if;
  return query
  with o as (
    select o.*, (coalesce(o.submitted_at, o.created_at) at time zone 'Asia/Colombo')::date as order_date,
           (o.completed_at at time zone 'Asia/Colombo')::date as done_date
      from orders o
     where o.status in ('submitted', 'approved')
  ), pay as (
    select p.order_id,
           jsonb_agg(jsonb_build_object('id', p.id, 'payment_no', p.payment_no, 'kind', p.kind, 'amount', p.amount, 'paid_on', p.paid_on,
                                        'reference', p.reference, 'note', p.note, 'status', p.status, 'files', jsonb_array_length(coalesce(p.files, '[]'::jsonb)),
                                        'created_by_name', p.created_by_name) order by p.paid_on, p.payment_no) as list,
           min(p.paid_on) filter (where p.status <> 'rejected') as first_paid,
           max(p.paid_on) filter (where p.status <> 'rejected') as last_paid
      from payments p group by p.order_id
  )
  select jsonb_build_object(
    'id', o.id, 'order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer, 'customer_number', o.customer_number,
    'coordinator', o.coordinator, 'seller', o.created_by_name, 'product_line', o.order_type_name, 'status', o.status, 'finance_status', o.finance_status,
    'production_status', o.production_status, 'order_date', o.order_date, 'delivery_date', o.delivery_date, 'completed_on', o.done_date,
    'subtotal', coalesce((select sum(coalesce((l->>'qty')::numeric, 0) * coalesce((l->>'unit')::numeric, 0)) from jsonb_array_elements(coalesce(f.pricing->'lines', '[]'::jsonb)) l), 0),
    'discount', coalesce((f.pricing->>'discount')::numeric, 0), 'extra', coalesce((f.pricing->>'extra')::numeric, 0),
    'total', coalesce(f.total, 0), 'paid', coalesce(f.paid, 0), 'pending', coalesce(f.pending, 0), 'pay_status', coalesce(f.pay_status, ''),
    'terms', coalesce(f.terms, ''),
    'invoice_id', i.id, 'invoice_no', i.invoice_no, 'invoice_date', i.issue_date, 'invoice_total', i.total,
    'payments', coalesce(pay.list, '[]'::jsonb))
  from o
  left join order_finance f on f.order_id = o.id
  left join order_invoices i on i.order_id = o.id
  left join pay on pay.order_id = o.id
  where o.order_date between p_from and p_to
     or o.done_date between p_from and p_to
     or i.issue_date between p_from and p_to
     or (pay.first_paid <= p_to and pay.last_paid >= p_from)
  order by o.order_date desc, o.order_number desc;
end $$;

revoke all on function save_order_invoice(uuid, jsonb), fin_report(date, date) from public, anon;
grant execute on function save_order_invoice(uuid, jsonb), fin_report(date, date) to authenticated;
