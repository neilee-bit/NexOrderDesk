-- PromoSys v0.5 - Finance first for every Marketing order, invoice numbers, customer addresses, quotations (letterheads,
-- AI quotation agent), no duplicate documents. Additive only.

-- ---------------------------------------------------------------------------- every Marketing order goes to Finance first
create or replace function finance_required() returns boolean language sql stable security definer set search_path = public as $$
  select true
$$;

-- ---------------------------------------------------------------------------- the same PDF is never listed twice
create or replace function _documents_once() returns trigger language plpgsql as $$
begin
  if exists (select 1 from documents where order_id = new.order_id and storage_path = new.storage_path) then return null; end if;
  return new;
end $$;
drop trigger if exists documents_once on documents;
create trigger documents_once before insert on documents for each row execute function _documents_once();
delete from documents d using documents e
 where d.order_id = e.order_id and d.storage_path = e.storage_path and d.ctid > e.ctid;

-- ---------------------------------------------------------------------------- invoice numbers (payments)
create or replace function next_invoice_no() returns text
language plpgsql stable security definer set search_path = public as $$
declare v_last text; v_pre text; v_digits text; v_suf text; v_n bigint; v_try text; i int := 0;
begin
  select reference into v_last from payments where reference ~ '[0-9]' order by created_at desc limit 1;
  if v_last is null then return ''; end if;
  v_pre := substring(v_last from '^(.*?)[0-9]+[^0-9]*$');
  v_digits := substring(v_last from '([0-9]+)[^0-9]*$');
  v_suf := substring(v_last from '[0-9]+([^0-9]*)$');
  select coalesce(max(substring(reference from '([0-9]+)[^0-9]*$')::numeric), v_digits::numeric)::bigint into v_n
    from payments where length(reference) < 40
     and reference ~ ('^' || regexp_replace(v_pre, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '[0-9]+' || regexp_replace(v_suf, '([^a-zA-Z0-9 ])', '\\\1', 'g') || '$');
  loop
    v_n := v_n + 1; i := i + 1;
    v_try := v_pre || lpad(v_n::text, length(v_digits), '0') || v_suf;
    exit when i > 500 or not exists (select 1 from payments where lower(reference) = lower(v_try) and status <> 'rejected');
  end loop;
  return v_try;
end $$;
grant execute on function next_invoice_no() to authenticated;

-- an invoice number belongs to one payment only
create or replace function _payments_invoice_once() returns trigger language plpgsql as $$
declare v payments;
begin
  if coalesce(new.reference, '') = '' or new.status = 'rejected' then return new; end if;
  select * into v from payments where lower(reference) = lower(new.reference) and status <> 'rejected' and id <> new.id limit 1;
  if v.id is not null then
    raise exception 'Invoice No. % is already used by payment #%.', new.reference, v.payment_no;
  end if;
  return new;
end $$;
drop trigger if exists payments_invoice_once on payments;
create trigger payments_invoice_once before insert or update of reference on payments for each row execute function _payments_invoice_once();

-- ---------------------------------------------------------------------------- customers: address, edit by the person who added them
alter table customers add column if not exists address text not null default '';
do $$ begin
  alter table customers add constraint customers_address_len check (length(address) <= 400);
exception when duplicate_object then null; end $$;

create or replace function save_customer(p_id uuid, p_name text, p_phone text, p_address text) returns customers
language plpgsql security definer set search_path = public as $$
declare v_me profiles; c customers; v_name text := regexp_replace(trim(coalesce(p_name, '')), '\s+', ' ', 'g');
begin
  v_me := me();
  if v_me.id is null or not (is_admin() or is_marketing() or is_clerk() or can_finance()) then raise exception 'Not allowed to register customers.'; end if;
  if v_name = '' then raise exception 'Enter the customer name.'; end if;
  if p_id is null then
    select * into c from customers where name_key = lower(v_name);
    if c.id is not null then
      -- already registered: fill what is still empty (only the Admin or the person who added it changes the rest)
      update customers set phone = case when phone = '' then left(coalesce(trim(p_phone), ''), 40) else phone end,
                           address = case when address = '' then left(coalesce(trim(p_address), ''), 400) else address end, updated_at = now()
       where id = c.id returning * into c;
      return c;
    end if;
    insert into customers (name, phone, address, created_by, created_by_name)
    values (left(v_name, 120), left(coalesce(trim(p_phone), ''), 40), left(coalesce(trim(p_address), ''), 400), v_me.id, v_me.display_name)
    returning * into c;
    return c;
  end if;
  select * into c from customers where id = p_id for update;
  if c.id is null then raise exception 'Customer not found.'; end if;
  if not (is_admin() or c.created_by = v_me.id) then raise exception 'Only the Admin or the person who registered this customer can change it.'; end if;
  if exists (select 1 from customers where name_key = lower(v_name) and id <> p_id) then raise exception 'A customer named "%" is registered already.', v_name; end if;
  update customers set name = left(v_name, 120), phone = left(coalesce(trim(p_phone), ''), 40), address = left(coalesce(trim(p_address), ''), 400),
         updated_at = now() where id = p_id returning * into c;
  return c;
end $$;
grant execute on function save_customer(uuid, text, text, text) to authenticated;

-- ---------------------------------------------------------------------------- quotations
create table if not exists quotations (
  id uuid primary key default gen_random_uuid(),
  quote_no text not null,
  letterhead text not null default 'pro' check (letterhead in ('pro', 'iro')),
  quote_date date not null default current_date,
  valid_days int not null default 14 check (valid_days between 0 and 365),
  customer text not null default '',
  customer_phone text not null default '',
  customer_address text not null default '',
  title text not null default '',
  items jsonb not null default '[]'::jsonb,
  discount numeric(14,2) not null default 0,
  notes text not null default '',
  show_payment boolean not null default true,
  total numeric(14,2) not null default 0,
  chat jsonb not null default '[]'::jsonb,
  created_by uuid references profiles(id) on delete set null,
  created_by_name text not null default '',
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  constraint quotations_sizes check (length(title) <= 200 and length(notes) <= 4000 and jsonb_array_length(items) <= 100)
);
create unique index if not exists quotations_no on quotations (lower(quote_no));
create index if not exists quotations_recent on quotations (updated_at desc);
alter table quotations enable row level security;
drop policy if exists quotations_read on quotations;
create policy quotations_read on quotations for select using (is_admin() or can_view_sheets() or can_finance());
revoke all on quotations from anon;
grant select on quotations to authenticated;

create or replace function next_quote_no() returns text
language plpgsql stable security definer set search_path = public as $$
declare v_last text; v_pre text; v_digits text; v_suf text; v_n bigint; v_try text; i int := 0;
begin
  select quote_no into v_last from quotations where quote_no ~ '[0-9]' order by created_at desc limit 1;
  if v_last is null then return 'QT-' || to_char(current_date, 'YY') || '001'; end if;
  v_pre := substring(v_last from '^(.*?)[0-9]+[^0-9]*$');
  v_digits := substring(v_last from '([0-9]+)[^0-9]*$');
  v_suf := substring(v_last from '[0-9]+([^0-9]*)$');
  v_n := v_digits::bigint;
  loop
    v_n := v_n + 1; i := i + 1;
    v_try := v_pre || lpad(v_n::text, length(v_digits), '0') || v_suf;
    exit when i > 500 or not exists (select 1 from quotations where lower(quote_no) = lower(v_try));
  end loop;
  return v_try;
end $$;

-- save (number given on the first save; a taken number moves on to the next free one)
create or replace function save_quotation(p_id uuid, p jsonb) returns quotations
language plpgsql security definer set search_path = public as $$
declare v_me profiles; q quotations; v_items jsonb; v_total numeric; v_no text;
begin
  v_me := me();
  if v_me.id is null or not (is_admin() or can_view_sheets() or can_finance()) then raise exception 'Not allowed to make quotations.'; end if;
  select coalesce(jsonb_agg(jsonb_build_object(
           'description', left(coalesce(i->>'description', ''), 500),
           'qty', round(greatest(0, _num(replace(i->>'qty', ',', ''))), 2),
           'unit_price', round(greatest(0, _num(replace(i->>'unit_price', ',', ''))), 2)) order by n), '[]'::jsonb)
    into v_items
    from jsonb_array_elements(case when jsonb_typeof(p->'items') = 'array' then p->'items' else '[]'::jsonb end) with ordinality t(i, n);
  select greatest(0, round(coalesce(sum(round((i->>'qty')::numeric * (i->>'unit_price')::numeric, 2)), 0) - greatest(0, _num(replace(p->>'discount', ',', ''))), 2))
    into v_total from jsonb_array_elements(v_items) i;
  if p_id is not null then select * into q from quotations where id = p_id for update; end if;
  if q.id is null then
    v_no := nullif(trim(coalesce(p->>'quote_no', '')), '');
    if v_no is null or exists (select 1 from quotations where lower(quote_no) = lower(v_no)) then v_no := next_quote_no(); end if;
    insert into quotations (id, quote_no, created_by, created_by_name) values (coalesce(p_id, gen_random_uuid()), left(v_no, 40), v_me.id, v_me.display_name)
    returning * into q;
  elsif not (is_admin() or q.created_by = v_me.id) then
    raise exception 'This quotation was made by %; only they or the Admin can change it (use Copy to make your own).', q.created_by_name;
  end if;
  update quotations set
    letterhead = case when p->>'letterhead' in ('pro', 'iro') then p->>'letterhead' else letterhead end,
    quote_date = coalesce(nullif(p->>'quote_date', '')::date, quote_date),
    valid_days = least(365, greatest(0, coalesce(nullif(p->>'valid_days', '')::int, valid_days))),
    customer = left(coalesce(p->>'customer', ''), 120), customer_phone = left(coalesce(p->>'customer_phone', ''), 40),
    customer_address = left(coalesce(p->>'customer_address', ''), 400), title = left(coalesce(p->>'title', ''), 200),
    items = v_items, discount = round(greatest(0, _num(replace(p->>'discount', ',', ''))), 2), notes = left(coalesce(p->>'notes', ''), 4000),
    show_payment = coalesce((p->>'show_payment')::boolean, show_payment), total = v_total,
    chat = case when jsonb_typeof(p->'chat') = 'array' then (select coalesce(jsonb_agg(x order by n), '[]'::jsonb) from
             (select x, n from jsonb_array_elements(p->'chat') with ordinality t(x, n) order by n desc limit 40) z) else chat end,
    updated_at = now()
  where id = q.id returning * into q;
  return q;
end $$;

create or replace function delete_quotation(p_id uuid) returns void
language plpgsql security definer set search_path = public as $$
declare q quotations;
begin
  select * into q from quotations where id = p_id;
  if q.id is null then return; end if;
  if not (is_admin() or q.created_by = auth.uid()) then raise exception 'Only the person who made the quotation or the Admin can delete it.'; end if;
  delete from quotations where id = p_id;
end $$;
grant execute on function next_quote_no(), save_quotation(uuid, jsonb), delete_quotation(uuid) to authenticated;

-- ---------------------------------------------------------------------------- AI quotation agent: the API key never reaches the PCs
create table if not exists agent_secrets (
  key text primary key,
  value text not null default '',
  updated_at timestamptz not null default now(),
  updated_by_name text not null default ''
);
alter table agent_secrets enable row level security;            -- no policies: only the server (edge function) reads it
revoke all on agent_secrets from anon, authenticated;

create or replace function admin_set_agent_key(p_key text) returns boolean
language plpgsql security definer set search_path = public as $$
begin
  if not is_admin() then raise exception 'Only the Admin can set the agent key.'; end if;
  insert into agent_secrets (key, value, updated_at, updated_by_name)
  values ('quote_agent', coalesce(trim(p_key), ''), now(), coalesce((select display_name from profiles where id = auth.uid()), ''))
  on conflict (key) do update set value = excluded.value, updated_at = now(), updated_by_name = excluded.updated_by_name;
  return coalesce(trim(p_key), '') <> '';
end $$;

create or replace function agent_key_set() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select value <> '' from agent_secrets where key = 'quote_agent'), false)
$$;
grant execute on function admin_set_agent_key(text), agent_key_set() to authenticated;

-- ---------------------------------------------------------------------------- signed-in staff only (not the anonymous key)
revoke all on function next_invoice_no(), save_customer(uuid, text, text, text), next_quote_no(), save_quotation(uuid, jsonb),
  delete_quotation(uuid), admin_set_agent_key(text), agent_key_set() from public, anon;
grant execute on function next_invoice_no(), save_customer(uuid, text, text, text), next_quote_no(), save_quotation(uuid, jsonb),
  delete_quotation(uuid), admin_set_agent_key(text), agent_key_set() to authenticated;
