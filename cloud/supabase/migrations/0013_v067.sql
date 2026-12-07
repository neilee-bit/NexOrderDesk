-- PromoSys v0.6.7 - invoice numbers of payments come automatically, continuing from the billing system's invoices.
-- Before: the next number counted only from invoice numbers already used on payments, so it stayed empty until someone
-- typed one. Now it is the next number after the last one used on a payment or in the billing-system reports
-- (Customers → Customer History / Total Outstanding: 000001277 → 000001278), in the same style (9 digits), and never a
-- number used already (on a payment or a billing-system invoice).

create or replace function next_invoice_no()
returns text language plpgsql stable security definer set search_path = public as $$
declare v_last text; v_pre text := ''; v_digits text := ''; v_suf text := ''; v_n bigint := 0; v_width int := 1;
        v_bill bigint; v_bill_width int; v_try text; i int := 0;
begin
  -- the last number used on a payment, and its style (prefix / digits / suffix)
  select reference into v_last from payments where reference ~ '[0-9]' and status <> 'rejected' order by created_at desc limit 1;
  if v_last is not null then
    v_pre := coalesce(substring(v_last from '^(.*?)[0-9]+[^0-9]*$'), '');
    v_digits := substring(v_last from '([0-9]+)[^0-9]*$');
    v_suf := coalesce(substring(v_last from '[0-9]+([^0-9]*)$'), '');
    v_width := length(v_digits);
    select coalesce(max(substring(reference from '([0-9]+)[^0-9]*$')::numeric), v_digits::numeric)::bigint into v_n
      from payments where length(reference) < 40 and status <> 'rejected'
       and reference ~ ('^' || regexp_replace(v_pre, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '[0-9]+' || regexp_replace(v_suf, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '$');
  end if;

  -- the billing system's invoice numbers (plain numbers like 000001277)
  select max(invoice_no::bigint), max(length(invoice_no)) into v_bill, v_bill_width
    from customer_invoices where invoice_no ~ '^[0-9]{1,15}$';
  if v_bill is not null and v_pre = '' and v_suf = '' then
    if v_last is null then v_width := v_bill_width; else v_width := greatest(v_width, v_bill_width); end if;
    v_n := greatest(v_n, v_bill);
  end if;
  if v_last is null and v_bill is null then return ''; end if;

  loop
    v_n := v_n + 1; i := i + 1;
    v_try := v_pre || lpad(v_n::text, v_width, '0') || v_suf;
    exit when i > 500
      or (not exists (select 1 from payments where lower(reference) = lower(v_try) and status <> 'rejected')
          and not exists (select 1 from customer_invoices where invoice_no = v_try));
  end loop;
  return v_try;
end $$;
revoke all on function next_invoice_no() from public, anon;
grant execute on function next_invoice_no() to authenticated;
