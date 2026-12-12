-- PromoSys v0.6.15: merge two customers (Finance / Admin).
-- The orders and quotations of the merged customer move to the kept customer (name and, when it had none or the old
-- number, the kept customer's phone - also inside the order sheet), the kept customer takes the missing phone / address,
-- and the merged customer is removed. Returns how many orders moved.
create or replace function merge_customers(p_keep uuid, p_merge uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
declare k customers; m customers; n_orders int := 0; n_quotes int := 0; v_phone text;
begin
  if not (is_admin() or can_finance()) then raise exception 'Only Finance or the Admin can merge customers.'; end if;
  if p_keep is null or p_merge is null or p_keep = p_merge then raise exception 'Choose two different customers.'; end if;
  select * into k from customers where id = p_keep for update;
  select * into m from customers where id = p_merge for update;
  if k.id is null or m.id is null then raise exception 'Customer not found.'; end if;
  v_phone := case when coalesce(k.phone, '') <> '' then k.phone else coalesce(m.phone, '') end;

  update orders o
     set customer = k.name,
         customer_number = case when coalesce(o.customer_number, '') in ('', coalesce(m.phone, '')) then v_phone else o.customer_number end,
         sheet = case when o.sheet is null or jsonb_typeof(o.sheet) <> 'object' then o.sheet
                      else jsonb_set(jsonb_set(o.sheet, '{customer}', to_jsonb(k.name)), '{customerNumber}',
                           to_jsonb(case when coalesce(o.customer_number, '') in ('', coalesce(m.phone, '')) then v_phone else o.customer_number end)) end,
         updated_at = now()
   where lower(regexp_replace(btrim(coalesce(o.customer, '')), '\s+', ' ', 'g')) = m.name_key;
  get diagnostics n_orders = row_count;

  update quotations set customer = k.name, customer_phone = case when coalesce(customer_phone, '') = '' then v_phone else customer_phone end, updated_at = now()
   where lower(regexp_replace(btrim(coalesce(customer, '')), '\s+', ' ', 'g')) = m.name_key;
  get diagnostics n_quotes = row_count;

  update customer_invoices set customer_id = k.id, customer = k.name where customer_id = m.id;

  update customers set phone = v_phone,
         address = case when coalesce(address, '') = '' then coalesce(m.address, '') else address end,
         updated_at = now()
   where id = k.id;
  delete from customers where id = m.id;
  return jsonb_build_object('orders', n_orders, 'quotations', n_quotes, 'kept', k.name, 'removed', m.name);
end $$;
revoke all on function merge_customers(uuid, uuid) from public, anon;
grant execute on function merge_customers(uuid, uuid) to authenticated;
