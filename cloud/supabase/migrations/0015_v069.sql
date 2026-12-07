-- PromoSys v0.6.9 - payment terms, samples, Finance edits payments and billing invoices, Finance corrects order details.
--
-- Payment terms (one model instead of special cases):
--   advance - the normal way: an advance before production, the rest by delivery (Finance checks the advance);
--   credit  - "pay after the job" (dealers: cut & print, print & press): no advance; the balance is due a number of days
--             after the job is done (the customer's credit days); an optional credit limit;
--   sample  - free or a token payment (Rs 0 / Rs 1.00): nothing is owed.
-- A customer has default terms (customers.pay_terms, credit_days, credit_limit); an order follows its customer unless Finance
-- (or the Order Clerk) sets other terms for that order (order_finance.terms; '' = the customer's terms).
-- Payments get the kind "sample" (amount 0 allowed for a free sample; Auto makes a payment of Rs 1.00 or less a sample and
-- marks the order as a sample).

-- ---------------------------------------------------------------- terms
alter table customers add column if not exists pay_terms text not null default 'advance';
alter table customers add column if not exists credit_days int not null default 30;
alter table customers add column if not exists credit_limit numeric(14,2) not null default 0;
do $$ begin
  if not exists (select 1 from pg_constraint where conname = 'customers_pay_terms') then
    alter table customers add constraint customers_pay_terms check (pay_terms in ('advance', 'credit'));
    alter table customers add constraint customers_credit_days check (credit_days between 0 and 365);
    alter table customers add constraint customers_credit_limit check (credit_limit >= 0 and credit_limit < 100000000);
  end if;
end $$;

alter table order_finance add column if not exists terms text not null default '';
alter table order_finance add column if not exists terms_by_name text not null default '';
alter table order_finance add column if not exists terms_at timestamptz;
do $$ begin
  if not exists (select 1 from pg_constraint where conname = 'order_finance_terms') then
    alter table order_finance add constraint order_finance_terms check (terms in ('', 'advance', 'credit', 'sample'));
  end if;
end $$;

-- the customer of an order (by name, like customers.name_key)
create or replace function _order_customer(p_name text) returns customers
language sql stable security definer set search_path = public as $$
  select * from customers where name_key = lower(regexp_replace(trim(coalesce(p_name, '')), '\s+', ' ', 'g')) limit 1
$$;

-- ---------------------------------------------------------------- samples
alter table payments drop constraint if exists payments_kind_check;
alter table payments add constraint payments_kind_check check (kind in ('advance', 'full', 'sample'));
alter table payments drop constraint if exists payments_amount_check;
alter table payments add constraint payments_amount_check check (amount >= 0 and amount < 100000000 and (amount > 0 or kind = 'sample'));

create or replace function add_payment(p_order uuid, p_client_key uuid, p_amount numeric, p_paid_on date, p_reference text, p_note text, p_kind text default null)
returns payments language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; p payments; f order_finance; v_kind text; v_dup payments;
        v_typed boolean := can_reports() and coalesce(trim(p_reference), '') <> '';
        v_ref text; v_try int := 0; v_amount numeric := round(coalesce(p_amount, 0), 2);
begin
  v_me := me();
  if v_me.id is null or not v_me.active then raise exception 'Sign in again.'; end if;
  select * into p from payments where client_key = p_client_key;
  if p.id is not null then return p; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null then raise exception 'Order not found.'; end if;
  if not (is_admin() or is_clerk() or can_finance() or (is_marketing() and o.created_by = v_me.id)) then
    raise exception 'Only Marketing (for their orders), the Order Clerk, Finance or the Admin can add payments.';
  end if;
  if o.status = 'declined' then raise exception 'This order was declined - correct it and send it again before adding payments.'; end if;
  if v_amount < 0 or (v_amount = 0 and coalesce(p_kind, '') <> 'sample') then
    raise exception 'Enter the payment amount (Rs 0 only for a free SAMPLE).';
  end if;
  if p_paid_on is null or p_paid_on > current_date + 1 or p_paid_on < current_date - 730 then raise exception 'Check the payment date.'; end if;
  f := _pay_recompute(p_order);
  -- Auto: Rs 1.00 or less is a sample, the rest advance until it covers the total
  v_kind := case when p_kind in ('advance', 'full', 'sample') then p_kind
                 when v_amount <= 1 then 'sample'
                 when f.total > 0 and f.paid + f.pending + v_amount >= f.total then 'full' else 'advance' end;
  -- a free sample gets no invoice number; only Finance, the Owners and the Admin type invoice numbers
  v_ref := case when v_typed then left(trim(p_reference), 80) when v_amount = 0 then '' else coalesce(next_invoice_no(), '') end;
  if v_amount > 0 then
    select * into v_dup from payments
     where order_id = p_order and status <> 'rejected' and amount = v_amount and paid_on = p_paid_on
       and created_by = v_me.id and created_at > now() - interval '10 minutes'
     limit 1;
    if v_dup.id is not null then
      raise exception 'This looks like payment #% again (same amount and date). Check the list before adding it twice.', v_dup.payment_no;
    end if;
  end if;
  loop
    begin
      insert into payments (order_id, kind, amount, paid_on, reference, note, client_key, created_by, created_by_name)
      values (p_order, v_kind, v_amount, p_paid_on, v_ref, left(coalesce(trim(p_note), ''), 1000),
              p_client_key, v_me.id, v_me.display_name)
      returning * into p;
      exit;
    exception when raise_exception then
      if v_typed or v_try >= 5 or sqlerrm not like 'Invoice No.%' then raise; end if;
      v_try := v_try + 1;
      v_ref := coalesce(next_invoice_no(), '');
    end;
  end loop;
  if v_kind = 'sample' then
    update order_finance set terms = 'sample', terms_by_name = v_me.display_name, terms_at = now()
     where order_id = p_order and terms in ('', 'advance');
  end if;
  perform _pay_recompute(p_order);
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'payment', 'Payment #' || p.payment_no || ' (' || upper(case v_kind when 'full' then 'full' when 'sample' then 'sample' else 'adv' end) || ') Rs '
          || to_char(p.amount, 'FM999,999,999,990.00') || ' added'
          || case when p.reference <> '' then ' - invoice ' || p.reference else '' end
          || case when v_kind = 'sample' and p.amount = 0 then ' - free sample' else ' - waiting for Finance' end,
          v_me.id, v_me.display_name);
  update orders set activity_at = now() where id = p_order;
  return p;
end $$;

-- ---------------------------------------------------------------- Finance edits a payment
create or replace function update_payment(p_id uuid, p_amount numeric, p_paid_on date, p_kind text, p_reference text, p_note text)
returns payments language plpgsql security definer set search_path = public as $$
declare v_me profiles; p payments; n payments; v_amount numeric := round(coalesce(p_amount, 0), 2); v_changes text[] := '{}';
begin
  v_me := me();
  if v_me.id is null or not v_me.active then raise exception 'Sign in again.'; end if;
  select * into p from payments where id = p_id for update;
  if p.id is null then raise exception 'Payment not found (it may have been deleted).'; end if;
  if not (is_admin() or can_finance() or (p.created_by = v_me.id and p.status = 'pending')) then
    raise exception 'Only Finance or the Admin can change this payment.';
  end if;
  if p_kind not in ('advance', 'full', 'sample') then raise exception 'Choose ADV, FULL or SAMPLE.'; end if;
  if v_amount < 0 or (v_amount = 0 and p_kind <> 'sample') then raise exception 'Enter the payment amount (Rs 0 only for a free SAMPLE).'; end if;
  if p_paid_on is null or p_paid_on > current_date + 1 or p_paid_on < current_date - 1460 then raise exception 'Check the payment date.'; end if;
  update payments set amount = v_amount, paid_on = p_paid_on, kind = p_kind,
         reference = case when can_reports() then left(coalesce(trim(p_reference), ''), 80) else reference end,
         note = left(coalesce(trim(p_note), ''), 1000)
   where id = p_id returning * into n;
  if n.amount <> p.amount then v_changes := v_changes || ('Rs ' || to_char(p.amount, 'FM999,999,990.00') || ' → ' || to_char(n.amount, 'FM999,999,990.00')); end if;
  if n.paid_on <> p.paid_on then v_changes := v_changes || ('date ' || to_char(p.paid_on, 'DD-Mon-YY') || ' → ' || to_char(n.paid_on, 'DD-Mon-YY')); end if;
  if n.kind <> p.kind then v_changes := v_changes || (upper(p.kind) || ' → ' || upper(n.kind)); end if;
  if n.reference <> p.reference then v_changes := v_changes || ('invoice ' || coalesce(nullif(p.reference, ''), '-') || ' → ' || coalesce(nullif(n.reference, ''), '-')); end if;
  if n.note <> p.note then v_changes := v_changes || 'note'::text; end if;
  if array_length(v_changes, 1) > 0 then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    values (p.order_id, 'payment', 'Payment #' || p.payment_no || ' changed by ' || v_me.display_name || ': ' || array_to_string(v_changes, ', '),
            v_me.id, v_me.display_name, case when p.created_by is distinct from v_me.id then p.created_by end);
  end if;
  if n.kind = 'sample' then
    update order_finance set terms = 'sample', terms_by_name = v_me.display_name, terms_at = now() where order_id = p.order_id and terms in ('', 'advance');
  end if;
  perform _pay_recompute(p.order_id);
  return n;
end $$;
revoke all on function update_payment(uuid, numeric, date, text, text, text) from public, anon;
grant execute on function update_payment(uuid, numeric, date, text, text, text) to authenticated;

-- ---------------------------------------------------------------- terms of an order / a customer
create or replace function set_order_terms(p_order uuid, p_terms text)
returns jsonb language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_old text;
begin
  v_me := me();
  if v_me.id is null or not (can_reports() or is_clerk()) then raise exception 'Only Finance, the Owners, the Order Clerk or the Admin can change payment terms.'; end if;
  if coalesce(p_terms, '') not in ('', 'advance', 'credit', 'sample') then raise exception 'Unknown payment terms.'; end if;
  select * into o from orders where id = p_order;
  if o.id is null then raise exception 'Order not found.'; end if;
  insert into order_finance (order_id) values (p_order) on conflict (order_id) do nothing;
  select terms into v_old from order_finance where order_id = p_order for update;
  update order_finance set terms = coalesce(p_terms, ''), terms_by_name = v_me.display_name, terms_at = now() where order_id = p_order;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'payment', 'Payment terms: ' || case coalesce(p_terms, '') when 'credit' then 'pay after the job' when 'sample' then 'sample (nothing owed)'
            when 'advance' then 'advance' else 'as the customer' end || ' - set by ' || v_me.display_name, v_me.id, v_me.display_name);
  perform _pay_recompute(p_order);
  return jsonb_build_object('terms', coalesce(p_terms, ''));
end $$;
revoke all on function set_order_terms(uuid, text) from public, anon;
grant execute on function set_order_terms(uuid, text) to authenticated;

create or replace function set_customer_terms(p_customer uuid, p_terms text, p_days int, p_limit numeric)
returns customers language plpgsql security definer set search_path = public as $$
declare v_me profiles; c customers;
begin
  v_me := me();
  if v_me.id is null or not can_reports() then raise exception 'Only Finance, the Owners or the Admin can change payment terms.'; end if;
  if p_terms not in ('advance', 'credit') then raise exception 'Choose advance or pay after the job.'; end if;
  update customers set pay_terms = p_terms, credit_days = greatest(0, least(365, coalesce(p_days, 30))),
         credit_limit = greatest(0, round(coalesce(p_limit, 0), 2)), updated_at = now()
   where id = p_customer returning * into c;
  if c.id is null then raise exception 'Customer not found.'; end if;
  return c;
end $$;
revoke all on function set_customer_terms(uuid, text, int, numeric) from public, anon;
grant execute on function set_customer_terms(uuid, text, int, numeric) to authenticated;

-- ---------------------------------------------------------------- Payment Management lists, with terms
-- views: pending (advance terms, not fully paid), credit (pay after the job, not fully paid), samples, completed (fully paid)
create or replace function payment_orders(p_view text, p_search text default '', p_limit int default 300)
returns jsonb language sql stable set search_path = public as $$
  select coalesce(jsonb_agg(r order by r_sort), '[]'::jsonb) from (
    select jsonb_build_object(
             'id', o.id, 'order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer,
             'customer_number', o.customer_number, 'coordinator', o.coordinator, 'delivery_date', o.delivery_date,
             'status', o.status, 'production_status', o.production_status, 'current_stage', o.current_stage,
             'completed_at', o.completed_at, 'preview', o.preview, 'created_at', o.created_at, 'order_type_name', o.order_type_name,
             'total', coalesce(f.total, 0), 'paid', coalesce(f.paid, 0), 'pending', coalesce(f.pending, 0), 'pay_status', coalesce(f.pay_status, 'unpaid'),
             'full_paid_at', f.full_paid_at, 'full_paid_by_name', coalesce(f.full_paid_by_name, ''),
             'terms', t.terms, 'terms_set', coalesce(f.terms, '') <> '', 'credit_days', t.days, 'credit_limit', t.climit,
             'due_date', case when t.terms = 'credit' then (coalesce(o.completed_at::date, o.delivery_date, o.created_at::date) + t.days) end,
             'adv_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                     from payments p where p.order_id = o.id and p.kind = 'advance' and p.status <> 'rejected'), ''),
             'full_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                      from payments p where p.order_id = o.id and p.kind = 'full' and p.status <> 'rejected'), ''),
             'waiting', (select count(*) from payments p where p.order_id = o.id and p.status = 'pending')) r,
           case when p_view = 'completed' then extract(epoch from now() - coalesce(f.full_paid_at, now()))
                when p_view = 'credit' then extract(epoch from (coalesce(o.completed_at::date, o.delivery_date, o.created_at::date) + t.days)::timestamp)
                when p_view = 'samples' then -extract(epoch from o.created_at)
                else extract(epoch from coalesce(o.delivery_date, now()::date)::timestamp) end r_sort
      from orders o left join order_finance f on f.order_id = o.id
      cross join lateral (
        select coalesce(nullif(f.terms, ''), c.pay_terms, 'advance') as terms, coalesce(c.credit_days, 30) as days, coalesce(c.credit_limit, 0) as climit
          from (select 1) one left join lateral (select * from _order_customer(o.customer)) c on c.id is not null) t
     where o.status in ('submitted', 'approved')
       and case p_view
             when 'completed' then coalesce(f.pay_status, '') = 'full' and t.terms <> 'sample'
             when 'credit' then t.terms = 'credit' and coalesce(f.pay_status, 'unpaid') <> 'full'
             when 'samples' then t.terms = 'sample'
             else t.terms = 'advance' and coalesce(f.pay_status, 'unpaid') <> 'full' end
       and (coalesce(p_search, '') = '' or concat_ws(' ', o.order_number, o.order_name, o.customer, o.customer_number, o.coordinator) ilike '%' || p_search || '%')
     order by r_sort
     limit least(greatest(coalesce(p_limit, 300), 1), 1000)
  ) q
$$;

-- ---------------------------------------------------------------- billing-system invoices: Finance receives payments and corrects them
create table if not exists invoice_changes (
  id bigserial primary key,
  invoice_no text not null,
  kind text not null check (kind in ('payment', 'edit')),
  amount numeric(14,2) not null default 0,
  paid_on date,
  note text not null default '' check (length(note) <= 500),
  before jsonb,
  after jsonb,
  by_id uuid,
  by_name text not null default '',
  at timestamptz not null default now()
);
create index if not exists invoice_changes_invoice on invoice_changes (invoice_no, at desc);
alter table invoice_changes enable row level security;
drop policy if exists invoice_changes_read on invoice_changes;
create policy invoice_changes_read on invoice_changes for select using (can_reports());
revoke all on invoice_changes from anon;
grant select on invoice_changes to authenticated;

create or replace function _invoice_json(i customer_invoices) returns jsonb language sql immutable as $$
  select jsonb_build_object('amount', i.amount, 'paid', i.paid, 'adjustments', i.adjustments, 'final_amount', i.final_amount,
                            'outstanding', i.outstanding, 'product_line', i.product_line, 'invoice_date', i.invoice_date, 'due_date', i.due_date)
$$;

create or replace function receive_invoice_payment(p_invoice text, p_amount numeric, p_paid_on date, p_note text)
returns customer_invoices language plpgsql security definer set search_path = public as $$
declare v_me profiles; i customer_invoices; n customer_invoices; v_amount numeric := round(coalesce(p_amount, 0), 2);
begin
  v_me := me();
  if v_me.id is null or not can_reports() then raise exception 'Only Finance, the Owners or the Admin can record invoice payments.'; end if;
  select * into i from customer_invoices where invoice_no = p_invoice for update;
  if i.invoice_no is null then raise exception 'Invoice % not found.', p_invoice; end if;
  if v_amount <= 0 then raise exception 'Enter the amount received.'; end if;
  if v_amount > i.outstanding + 0.005 then
    raise exception 'Rs % is more than the outstanding Rs % of invoice %.', to_char(v_amount, 'FM999,999,990.00'), to_char(i.outstanding, 'FM999,999,990.00'), p_invoice;
  end if;
  if p_paid_on is null or p_paid_on > current_date + 1 or p_paid_on < current_date - 1460 then raise exception 'Check the payment date.'; end if;
  update customer_invoices set paid = paid + v_amount, outstanding = outstanding - v_amount, imported_at = now()
   where invoice_no = p_invoice returning * into n;
  insert into invoice_changes (invoice_no, kind, amount, paid_on, note, before, after, by_id, by_name)
  values (p_invoice, 'payment', v_amount, p_paid_on, left(coalesce(trim(p_note), ''), 500), _invoice_json(i), _invoice_json(n), v_me.id, v_me.display_name);
  return n;
end $$;
revoke all on function receive_invoice_payment(text, numeric, date, text) from public, anon;
grant execute on function receive_invoice_payment(text, numeric, date, text) to authenticated;

create or replace function edit_invoice(p_invoice text, p_amount numeric, p_paid numeric, p_adjustments numeric, p_outstanding numeric,
                                        p_product_line text, p_invoice_date date, p_due_date date, p_note text)
returns customer_invoices language plpgsql security definer set search_path = public as $$
declare v_me profiles; i customer_invoices; n customer_invoices;
begin
  v_me := me();
  if v_me.id is null or not can_reports() then raise exception 'Only Finance, the Owners or the Admin can change invoices.'; end if;
  select * into i from customer_invoices where invoice_no = p_invoice for update;
  if i.invoice_no is null then raise exception 'Invoice % not found.', p_invoice; end if;
  if coalesce(p_amount, 0) < 0 or coalesce(p_paid, 0) < 0 or coalesce(p_outstanding, 0) < -100000000 then raise exception 'Check the amounts.'; end if;
  update customer_invoices set
    amount = round(coalesce(p_amount, amount), 2), paid = round(coalesce(p_paid, paid), 2),
    adjustments = round(coalesce(p_adjustments, adjustments), 2),
    final_amount = round(coalesce(p_amount, amount) + coalesce(p_adjustments, adjustments), 2),
    outstanding = round(coalesce(p_outstanding, outstanding), 2),
    product_line = left(coalesce(trim(p_product_line), product_line), 20),
    invoice_date = p_invoice_date, due_date = p_due_date, imported_at = now()
   where invoice_no = p_invoice returning * into n;
  insert into invoice_changes (invoice_no, kind, amount, note, before, after, by_id, by_name)
  values (p_invoice, 'edit', n.outstanding - i.outstanding, left(coalesce(trim(p_note), ''), 500), _invoice_json(i), _invoice_json(n), v_me.id, v_me.display_name);
  return n;
end $$;
revoke all on function edit_invoice(text, numeric, numeric, numeric, numeric, text, date, date, text) from public, anon;
grant execute on function edit_invoice(text, numeric, numeric, numeric, numeric, text, date, date, text) to authenticated;

-- ---------------------------------------------------------------- Finance corrects the details of an order (sheet and header)
create or replace function finance_update_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_pdf_path text, p_file_name text)
returns orders language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_ver int; v_expected text; v_number text;
begin
  v_me := me();
  if v_me.id is null or not can_finance() then raise exception 'Only Finance or the Admin can correct orders here.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null or o.status not in ('submitted', 'approved') then raise exception 'Only orders that were sent (or are in production) can be corrected.'; end if;
  v_expected := p_order->>'expected_updated_at';
  if v_expected is not null and v_expected <> '' and o.updated_at > v_expected::timestamptz + interval '1 millisecond' then
    raise exception 'Someone else saved this order in the meantime. Close it, open it again and repeat your change.';
  end if;
  v_number := o.order_number;                                            -- Finance does not change order numbers
  o := _order_header(o, p_order - 'expected_updated_at' - 'workflow_key' - 'order_number');
  update orders set
    order_name = o.order_name, customer = o.customer, customer_number = o.customer_number,
    coordinator = o.coordinator, delivery_date = o.delivery_date, sheet = coalesce(p_sheet, sheet),
    pdf_path = coalesce(nullif(p_pdf_path, ''), pdf_path), order_number = v_number, updated_at = now(), activity_at = now()
  where id = p_id;
  if coalesce(p_pdf_path, '') <> '' then
    select coalesce(max(version), 0) + 1 into v_ver from documents where order_id = p_id;
    insert into documents (order_id, file_name, storage_path, version, created_by, created_by_name)
    values (p_id, coalesce(nullif(p_file_name, ''), 'Order_' || v_number || '.pdf'), p_pdf_path, v_ver, v_me.id, v_me.display_name);
  end if;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (p_id, 'edited', 'Order details corrected by Finance (' || v_me.display_name || ')', v_me.id, v_me.display_name,
          case when o.created_by is distinct from v_me.id then o.created_by end);
  select * into o from orders where id = p_id;
  return o;
end $$;
revoke all on function finance_update_order(uuid, jsonb, jsonb, text, text) from public, anon;
grant execute on function finance_update_order(uuid, jsonb, jsonb, text, text) to authenticated;
