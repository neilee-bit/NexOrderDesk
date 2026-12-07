-- PromoSys - invoice history of the customers from the billing system (Customer History Report / Total Outstanding Report,
-- 07 Dec 2026). One row per invoice, linked to the registered customer. Read by the Admin, Owners and Finance (like the other
-- money reports); written only by the import (service role) - the app does not change these rows.
create table if not exists customer_invoices (
  invoice_no text primary key check (length(invoice_no) between 1 and 20),
  customer_id uuid references customers(id) on delete set null,
  customer text not null check (length(customer) between 1 and 120),
  phone text not null default '' check (length(phone) <= 40),
  product_line text not null default '' check (length(product_line) <= 20),   -- GMT / Subli / EMB (Outstanding Report only)
  invoice_date date,                                                          -- Outstanding Report only
  due_date date,                                                              -- Outstanding Report only
  amount numeric(14,2) not null default 0,          -- invoice amount
  paid numeric(14,2) not null default 0,            -- paid / advanced amount
  adjustments numeric(14,2) not null default 0,     -- deductions / additions
  final_amount numeric(14,2) not null default 0,
  outstanding numeric(14,2) not null default 0,
  source text not null default 'billing system' check (length(source) <= 60),
  imported_at timestamptz not null default now()
);
create index if not exists customer_invoices_customer on customer_invoices (customer_id);
create index if not exists customer_invoices_name on customer_invoices (lower(regexp_replace(trim(customer), '\s+', ' ', 'g')));
alter table customer_invoices enable row level security;
drop policy if exists customer_invoices_read on customer_invoices;
create policy customer_invoices_read on customer_invoices for select using (can_reports());
revoke all on customer_invoices from anon;
grant select on customer_invoices to authenticated;

-- per customer: invoices, invoiced, paid, outstanding, last invoice (Admin / Owners / Finance)
create or replace function customer_invoice_summary() returns table (
  customer_id uuid, customer text, phone text, invoices int, amount numeric, paid numeric, outstanding numeric,
  last_invoice text, last_date date, product_lines text)
language plpgsql stable security definer set search_path = public as $$
begin
  if not can_reports() then raise exception 'Payment details are for the Owners, Finance and the Admin.'; end if;
  return query
  select i.customer_id, min(i.customer), max(i.phone), count(*)::int, sum(i.final_amount), sum(i.paid), sum(i.outstanding),
         max(i.invoice_no), max(i.invoice_date), string_agg(distinct nullif(i.product_line, ''), ', ')
    from customer_invoices i
   group by i.customer_id, lower(regexp_replace(trim(i.customer), '\s+', ' ', 'g'))
   order by sum(i.outstanding) desc, min(i.customer);
end $$;
revoke all on function customer_invoice_summary() from public, anon;
grant execute on function customer_invoice_summary() to authenticated;
