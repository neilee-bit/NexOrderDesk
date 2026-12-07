-- PromoSys - update the customers and their billing-system invoices from a report PDF read in the app
-- (Customers → Update from PDF: "Customer History Report" or "Total Outstanding Report").
-- Admin, Owners and Finance only. One call applies the whole report (in one transaction):
--   * customers that are not registered yet are registered (name + phone); a missing phone is filled in;
--   * invoices that are new are added, changed invoices are updated, the same ones are left as they are.
-- The Customer History Report brings the phone, deductions / additions and the final amount; the Total Outstanding Report
-- brings the product line, invoice date and due date. Each keeps what only the other report has.

create table if not exists billing_imports (
  id bigserial primary key,
  kind text not null check (kind in ('history', 'outstanding')),
  file_name text not null default '' check (length(file_name) <= 200),
  generated_on text not null default '' check (length(generated_on) <= 60),
  rows int not null default 0,
  added int not null default 0,
  updated int not null default 0,
  unchanged int not null default 0,
  new_customers int not null default 0,
  phones_added int not null default 0,
  imported_by uuid,
  imported_by_name text not null default '',
  imported_at timestamptz not null default now()
);
alter table billing_imports enable row level security;
drop policy if exists billing_imports_read on billing_imports;
create policy billing_imports_read on billing_imports for select using (can_reports());
revoke all on billing_imports from anon;
grant select on billing_imports to authenticated;

create or replace function import_billing_report(p_kind text, p_rows jsonb, p_file text default '', p_generated text default '')
returns jsonb language plpgsql security definer set search_path = public as $$
declare
  v_me profiles;
  v_n int; v_added int := 0; v_updated int := 0; v_new_cust int := 0; v_phones int := 0;
  v_source text;
begin
  if not can_reports() then raise exception 'Only the Admin, the Owners and Finance can update the billing reports.'; end if;
  if p_kind not in ('history', 'outstanding') then raise exception 'Unknown report.'; end if;
  if p_rows is null or jsonb_typeof(p_rows) <> 'array' then raise exception 'No invoices.'; end if;
  v_n := jsonb_array_length(p_rows);
  if v_n = 0 then raise exception 'No invoices in the report.'; end if;
  if v_n > 50000 then raise exception 'Too many lines (% - at most 50,000).', v_n; end if;
  select * into v_me from profiles where id = auth.uid();
  v_source := left((case p_kind when 'history' then 'Customer History Report' else 'Total Outstanding Report' end)
                   || case when coalesce(p_generated, '') <> '' then ' (' || p_generated || ')' else '' end, 60);

  -- the lines, cleaned (the last line of an invoice wins)
  create temp table _bill on commit drop as
  select distinct on (inv)
         inv, left(name, 120) as name, lower(left(name, 120)) as key, left(phone, 40) as phone, left(pl, 20) as product_line,
         idate, ddate, amount, paid, adjustments, final_amount, outstanding
    from (
      select o as ord,
             left(trim(r->>'invoice_no'), 20) as inv,
             regexp_replace(trim(coalesce(r->>'customer', '')), '\s+', ' ', 'g') as name,
             regexp_replace(trim(coalesce(r->>'phone', '')), '\s+', '', 'g') as phone,
             trim(coalesce(r->>'product_line', '')) as pl,
             nullif(r->>'invoice_date', '')::date as idate,
             nullif(r->>'due_date', '')::date as ddate,
             coalesce(nullif(r->>'amount', '')::numeric, 0) as amount,
             coalesce(nullif(r->>'paid', '')::numeric, 0) as paid,
             coalesce(nullif(r->>'adjustments', '')::numeric, 0) as adjustments,
             nullif(r->>'final_amount', '')::numeric as final_amount,
             coalesce(nullif(r->>'outstanding', '')::numeric, 0) as outstanding
        from jsonb_array_elements(p_rows) with ordinality as t(r, o)
    ) x
   where inv <> '' and name <> ''
   order by inv, ord desc;

  -- customers that are not registered yet
  insert into customers (name, phone, created_by, created_by_name)
  select distinct on (b.key) b.name, b.phone, v_me.id, coalesce(v_me.display_name, '')
    from _bill b
   where not exists (select 1 from customers c where c.name_key = b.key)
   order by b.key, (b.phone = ''), b.inv desc;
  get diagnostics v_new_cust = row_count;

  -- a phone number for registered customers that have none
  update customers c set phone = p.phone, updated_at = now()
    from (select distinct on (key) key, phone from _bill where phone <> '' order by key, inv desc) p
   where c.name_key = p.key and c.phone = '';
  get diagnostics v_phones = row_count;

  -- the invoices: new ones added, changed ones updated
  with up as (
    insert into customer_invoices as ci (invoice_no, customer_id, customer, phone, product_line, invoice_date, due_date,
                                         amount, paid, adjustments, final_amount, outstanding, source, imported_at)
    select b.inv, c.id, b.name, b.phone, b.product_line, b.idate, b.ddate,
           b.amount, b.paid,
           case when p_kind = 'history' then b.adjustments else 0 end,
           case when p_kind = 'history' then coalesce(b.final_amount, b.amount + b.adjustments) else b.amount end,
           b.outstanding, v_source, now()
      from _bill b join customers c on c.name_key = b.key
    on conflict (invoice_no) do update set
      customer_id  = excluded.customer_id,
      customer     = excluded.customer,
      phone        = case when excluded.phone <> '' then excluded.phone else ci.phone end,
      product_line = case when p_kind = 'outstanding' then excluded.product_line else ci.product_line end,
      invoice_date = case when p_kind = 'outstanding' then excluded.invoice_date else ci.invoice_date end,
      due_date     = case when p_kind = 'outstanding' then excluded.due_date else ci.due_date end,
      amount       = excluded.amount,
      paid         = excluded.paid,
      adjustments  = case when p_kind = 'history' then excluded.adjustments else ci.adjustments end,
      final_amount = case when p_kind = 'history' then excluded.final_amount else excluded.amount + ci.adjustments end,
      outstanding  = excluded.outstanding,
      source       = excluded.source,
      imported_at  = now()
    where (ci.customer_id, ci.customer, ci.phone, ci.product_line, ci.invoice_date, ci.due_date, ci.amount, ci.paid,
           ci.adjustments, ci.final_amount, ci.outstanding)
          is distinct from
          (excluded.customer_id, excluded.customer,
           case when excluded.phone <> '' then excluded.phone else ci.phone end,
           case when p_kind = 'outstanding' then excluded.product_line else ci.product_line end,
           case when p_kind = 'outstanding' then excluded.invoice_date else ci.invoice_date end,
           case when p_kind = 'outstanding' then excluded.due_date else ci.due_date end,
           excluded.amount, excluded.paid,
           case when p_kind = 'history' then excluded.adjustments else ci.adjustments end,
           case when p_kind = 'history' then excluded.final_amount else excluded.amount + ci.adjustments end,
           excluded.outstanding)
    returning (xmax = 0) as inserted
  )
  select count(*) filter (where inserted), count(*) filter (where not inserted) into v_added, v_updated from up;

  select count(*) into v_n from _bill;
  insert into billing_imports (kind, file_name, generated_on, rows, added, updated, unchanged, new_customers, phones_added, imported_by, imported_by_name)
  values (p_kind, left(coalesce(p_file, ''), 200), left(coalesce(p_generated, ''), 60), v_n, v_added, v_updated, v_n - v_added - v_updated,
          v_new_cust, v_phones, v_me.id, coalesce(v_me.display_name, ''));

  return jsonb_build_object('rows', v_n, 'added', v_added, 'updated', v_updated, 'unchanged', v_n - v_added - v_updated,
                            'new_customers', v_new_cust, 'phones_added', v_phones);
end $$;
revoke all on function import_billing_report(text, jsonb, text, text) from public, anon;
grant execute on function import_billing_report(text, jsonb, text, text) to authenticated;

-- the first import (the two reports of 07 Dec 2026, loaded by migration 0011) in the log
insert into billing_imports (kind, file_name, generated_on, rows, added, updated, unchanged, new_customers, imported_by_name, imported_at)
select 'history', 'Customer_History_Report.pdf', '07 Dec 2026, 08:49 AM', 1276, 1276, 0, 0, 0, 'First import', now() - interval '1 minute'
 where not exists (select 1 from billing_imports);
insert into billing_imports (kind, file_name, generated_on, rows, added, updated, unchanged, new_customers, imported_by_name, imported_at)
select 'outstanding', 'customers_231.pdf', '07 Dec 2026, 08:48 AM', 47, 0, 47, 0, 0, 'First import', now()
 where (select count(*) from billing_imports) = 1;
