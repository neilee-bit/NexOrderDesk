-- PromoSys v0.6 - Owners department, tasks & messages between sections, section notes on orders, reports (income by
-- day / month / year, outstanding), AI agent memory, quotation letter layout fields. Additive only.

-- ---------------------------------------------------------------------------- Owners
insert into departments (key, name, sort) values ('owner', 'Owners', 5) on conflict (key) do nothing;

create or replace function is_owner() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select department = 'owner' from profiles where id = auth.uid() and active), false)
$$;

-- reports / outstanding / customer payments: the Admin, Owners and Finance
create or replace function can_reports() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select is_admin or department = 'owner' or can_finance_check from profiles where id = auth.uid() and active), false)
$$;

-- ---------------------------------------------------------------------------- tasks & messages
create table if not exists tasks (
  id uuid primary key default gen_random_uuid(),
  title text not null check (length(title) between 1 and 200),
  body text not null default '' check (length(body) <= 2000),
  to_department text,                         -- null = everyone
  order_id uuid references orders(id) on delete set null,
  order_number text not null default '',
  important boolean not null default false,
  due_date date,
  done boolean not null default false,
  done_by_name text not null default '',
  done_at timestamptz,
  created_by uuid references profiles(id) on delete set null,
  created_by_name text not null default '',
  created_at timestamptz not null default now()
);
create index if not exists tasks_recent on tasks (done, created_at desc);
alter table tasks enable row level security;
drop policy if exists tasks_read on tasks;
-- my_department() is only set for section leaders: tasks use the department of every user
create or replace function my_dept() returns text language sql stable security definer set search_path = public as $$
  select department from profiles where id = auth.uid() and active
$$;
create policy tasks_read on tasks for select using (
  is_admin() or is_owner() or created_by = auth.uid() or to_department is null or to_department = my_dept());
revoke all on tasks from anon;
grant select on tasks to authenticated;

create or replace function save_task(p jsonb) returns tasks
language plpgsql security definer set search_path = public as $$
declare v_me profiles; t tasks; v_order orders;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Sign in first.'; end if;
  if nullif(trim(coalesce(p->>'title', '')), '') is null then raise exception 'Write the task.'; end if;
  if nullif(p->>'order_id', '') is not null then select * into v_order from orders where id = (p->>'order_id')::uuid; end if;
  insert into tasks (title, body, to_department, order_id, order_number, important, due_date, created_by, created_by_name)
  values (left(trim(p->>'title'), 200), left(coalesce(p->>'body', ''), 2000),
          nullif(coalesce(p->>'to_department', ''), ''), v_order.id,
          coalesce(v_order.order_number, left(coalesce(p->>'order_number', ''), 40)),
          coalesce((p->>'important')::boolean, false), nullif(p->>'due_date', '')::date, v_me.id, v_me.display_name)
  returning * into t;
  return t;
end $$;

create or replace function set_task_done(p_id uuid, p_done boolean) returns tasks
language plpgsql security definer set search_path = public as $$
declare v_me profiles; t tasks;
begin
  v_me := me();
  select * into t from tasks where id = p_id for update;
  if t.id is null then raise exception 'Task not found.'; end if;
  if not (v_me.is_admin or v_me.department = 'owner' or t.created_by = v_me.id or t.to_department is null or t.to_department = v_me.department) then
    raise exception 'This task is for another section.';
  end if;
  update tasks set done = p_done, done_at = case when p_done then now() end, done_by_name = case when p_done then v_me.display_name else '' end
   where id = p_id returning * into t;
  return t;
end $$;

create or replace function delete_task(p_id uuid) returns void
language plpgsql security definer set search_path = public as $$
declare t tasks;
begin
  select * into t from tasks where id = p_id;
  if t.id is null then return; end if;
  if not (is_admin() or is_owner() or t.created_by = auth.uid()) then raise exception 'Only the person who wrote the task can delete it.'; end if;
  delete from tasks where id = p_id;
end $$;

-- ---------------------------------------------------------------------------- section notes on orders (why an order is late)
create table if not exists order_notes (
  id uuid primary key default gen_random_uuid(),
  order_id uuid not null references orders(id) on delete cascade,
  stage_key text not null default '',
  department text not null default '',
  note text not null check (length(note) between 1 and 1000),
  created_by uuid references profiles(id) on delete set null,
  created_by_name text not null default '',
  created_at timestamptz not null default now()
);
create index if not exists order_notes_order on order_notes (order_id, created_at desc);
alter table order_notes enable row level security;
drop policy if exists order_notes_read on order_notes;
create policy order_notes_read on order_notes for select using (exists (select 1 from orders o where o.id = order_notes.order_id));
revoke all on order_notes from anon;
grant select on order_notes to authenticated;

create or replace function add_order_note(p_order uuid, p_stage text, p_note text) returns order_notes
language plpgsql security definer set search_path = public as $$
declare v_me profiles; n order_notes;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Sign in first.'; end if;
  if not (v_me.is_admin or v_me.can_view_progress or v_me.can_view_sheets or v_me.department = 'owner' or array_length(v_me.stage_permissions, 1) > 0) then
    raise exception 'Not allowed.';
  end if;
  if not exists (select 1 from orders where id = p_order and status = 'approved') then raise exception 'Order not found.'; end if;
  if nullif(trim(coalesce(p_note, '')), '') is null then raise exception 'Write the note.'; end if;
  insert into order_notes (order_id, stage_key, department, note, created_by, created_by_name)
  values (p_order, left(coalesce(p_stage, ''), 40), v_me.department, left(trim(p_note), 1000), v_me.id, v_me.display_name)
  returning * into n;
  return n;
end $$;

create or replace function delete_order_note(p_id uuid) returns void
language plpgsql security definer set search_path = public as $$
begin
  delete from order_notes where id = p_id and (created_by = auth.uid() or is_admin());
end $$;

-- ---------------------------------------------------------------------------- reports
-- received = verified (approved) payments by paid date; waiting = sent, not verified yet; orders = approved orders and their value
create or replace function report_income(p_from date, p_to date, p_group text) returns table (
  period date, received numeric, waiting numeric, payments int, orders int, order_value numeric)
language plpgsql stable security definer set search_path = public as $$
declare g text := case when p_group in ('day', 'week', 'month', 'year') then p_group else 'day' end;
begin
  if not can_reports() then raise exception 'Reports are for the Owners, Finance and the Admin.'; end if;
  return query
  with pay as (
    select date_trunc(g, p.paid_on)::date d,
           sum(case when p.status = 'approved' then p.amount else 0 end) rec,
           sum(case when p.status = 'pending' then p.amount else 0 end) wait,
           count(*) filter (where p.status <> 'rejected') n
      from payments p where p.paid_on between p_from and p_to group by 1),
  ord as (
    select date_trunc(g, (o.approved_at at time zone 'Asia/Colombo'))::date d, count(*) n, sum(coalesce(f.total, 0)) val
      from orders o left join order_finance f on f.order_id = o.id
     where o.status = 'approved' and (o.approved_at at time zone 'Asia/Colombo')::date between p_from and p_to group by 1)
  select coalesce(pay.d, ord.d), coalesce(pay.rec, 0), coalesce(pay.wait, 0), coalesce(pay.n, 0)::int, coalesce(ord.n, 0)::int, coalesce(ord.val, 0)
    from pay full join ord on ord.d = pay.d
   order by 1;
end $$;

create or replace function report_summary() returns jsonb
language plpgsql stable security definer set search_path = public as $$
declare v_today date := (now() at time zone 'Asia/Colombo')::date; r jsonb;
begin
  if not can_reports() then raise exception 'Reports are for the Owners, Finance and the Admin.'; end if;
  select jsonb_build_object(
    'today', coalesce(sum(amount) filter (where status = 'approved' and paid_on = v_today), 0),
    'week', coalesce(sum(amount) filter (where status = 'approved' and paid_on > v_today - 7), 0),
    'month', coalesce(sum(amount) filter (where status = 'approved' and paid_on >= date_trunc('month', v_today)), 0),
    'year', coalesce(sum(amount) filter (where status = 'approved' and paid_on >= date_trunc('year', v_today)), 0),
    'waiting', coalesce(sum(amount) filter (where status = 'pending'), 0),
    'waiting_count', count(*) filter (where status = 'pending'))
    into r from payments;
  select r || jsonb_build_object(
    'outstanding', coalesce(sum(f.pending) filter (where f.pending > 0), 0),
    'outstanding_orders', count(*) filter (where f.pending > 0),
    'order_value_month', coalesce(sum(f.total) filter (where o.approved_at >= date_trunc('month', now())), 0))
    into r from orders o join order_finance f on f.order_id = o.id where o.status = 'approved';
  return r;
end $$;

-- every order of a customer with its money (Owners / Finance / Admin)
create or replace function customer_orders(p_customer text) returns table (
  order_id uuid, order_number text, order_name text, status text, production_status text, delivery_date date,
  approved_at timestamptz, total numeric, paid numeric, pending numeric, pay_status text, waiting numeric)
language plpgsql stable security definer set search_path = public as $$
begin
  if not can_reports() then raise exception 'Payment details are for the Owners, Finance and the Admin.'; end if;
  return query
  select o.id, o.order_number, o.order_name, o.status, o.production_status, o.delivery_date, o.approved_at,
         coalesce(f.total, 0), coalesce(f.paid, 0), coalesce(f.pending, 0), coalesce(f.pay_status, 'unpaid'),
         coalesce((select sum(p.amount) from payments p where p.order_id = o.id and p.status = 'pending'), 0)
    from orders o left join order_finance f on f.order_id = o.id
   where o.status <> 'draft' and lower(regexp_replace(trim(o.customer), '\s+', ' ', 'g')) = lower(regexp_replace(trim(coalesce(p_customer, '')), '\s+', ' ', 'g'))
   order by coalesce(o.approved_at, o.created_at) desc
   limit 500;
end $$;

-- customers with a balance (Owners / Finance / Admin)
create or replace function outstanding_customers() returns table (customer text, orders int, total numeric, paid numeric, pending numeric, oldest date)
language plpgsql stable security definer set search_path = public as $$
begin
  if not can_reports() then raise exception 'Outstanding is for the Owners, Finance and the Admin.'; end if;
  return query
  select min(trim(o.customer)), count(*)::int, sum(f.total), sum(f.paid), sum(f.pending), min(o.delivery_date)
    from orders o join order_finance f on f.order_id = o.id
   where o.status = 'approved' and f.pending > 0 and trim(o.customer) <> ''
   group by lower(regexp_replace(trim(o.customer), '\s+', ' ', 'g'))
   order by sum(f.pending) desc
   limit 500;
end $$;

-- ---------------------------------------------------------------------------- AI agent memory (prices, facts the team taught it)
create table if not exists agent_memory (
  id uuid primary key default gen_random_uuid(),
  kind text not null default 'fact' check (kind in ('price', 'fact', 'term', 'customer')),
  text text not null check (length(text) between 2 and 600),
  created_by uuid references profiles(id) on delete set null,
  created_by_name text not null default '',
  created_at timestamptz not null default now()
);
alter table agent_memory enable row level security;
drop policy if exists agent_memory_read on agent_memory;
create policy agent_memory_read on agent_memory for select using (is_admin() or can_view_sheets() or can_finance() or is_owner());
revoke all on agent_memory from anon;
grant select on agent_memory to authenticated;

create or replace function add_agent_memory(p_kind text, p_text text) returns agent_memory
language plpgsql security definer set search_path = public as $$
declare v_me profiles; m agent_memory;
begin
  v_me := me();
  if v_me.id is null or not (v_me.is_admin or v_me.can_view_sheets or v_me.can_finance_check or v_me.department = 'owner') then raise exception 'Not allowed.'; end if;
  if (select count(*) from agent_memory) >= 400 then raise exception 'The assistant memory is full (400). The Admin can remove old notes.'; end if;
  insert into agent_memory (kind, text, created_by, created_by_name)
  values (case when p_kind in ('price', 'fact', 'term', 'customer') then p_kind else 'fact' end, left(trim(p_text), 600), v_me.id, v_me.display_name)
  returning * into m;
  return m;
end $$;

create or replace function delete_agent_memory(p_id uuid) returns void
language plpgsql security definer set search_path = public as $$
begin
  if not (is_admin() or exists (select 1 from agent_memory where id = p_id and created_by = auth.uid())) then
    raise exception 'Only the Admin or the person who taught it can remove it.';
  end if;
  delete from agent_memory where id = p_id;
end $$;

-- several provider keys (OpenRouter, Groq, ...): agent_secrets key = 'quote_agent:<provider>'
create or replace function admin_set_provider_key(p_provider text, p_key text) returns boolean
language plpgsql security definer set search_path = public as $$
declare k text := 'quote_agent:' || lower(regexp_replace(coalesce(p_provider, ''), '[^a-zA-Z0-9_-]', '', 'g'));
begin
  if not is_admin() then raise exception 'Only the Admin can set the agent keys.'; end if;
  if k = 'quote_agent:' then raise exception 'Pick the provider.'; end if;
  insert into agent_secrets (key, value, updated_at, updated_by_name)
  values (k, coalesce(trim(p_key), ''), now(), coalesce((select display_name from profiles where id = auth.uid()), ''))
  on conflict (key) do update set value = excluded.value, updated_at = now(), updated_by_name = excluded.updated_by_name;
  return coalesce(trim(p_key), '') <> '';
end $$;

create or replace function agent_keys_set() returns text[] language sql stable security definer set search_path = public as $$
  select coalesce(array_agg(substr(key, 13)) filter (where value <> '' and key like 'quote_agent:%'), '{}') from agent_secrets
$$;

-- ---------------------------------------------------------------------------- quotations: letter layout
alter table quotations add column if not exists salutation text not null default 'Dear Sir,';
alter table quotations add column if not exists intro text not null default '';
alter table quotations add column if not exists closing text not null default '';
alter table quotations add column if not exists sign_name text not null default '';
alter table quotations add column if not exists sign_title text not null default '';
alter table quotations add column if not exists sign_phone text not null default '';
alter table quotations add column if not exists show_total boolean not null default false;
alter table quotations add column if not exists copied_from text not null default '';

create or replace function save_quotation(p_id uuid, p jsonb) returns quotations
language plpgsql security definer set search_path = public as $$
declare v_me profiles; q quotations; v_items jsonb; v_total numeric; v_no text;
begin
  v_me := me();
  if v_me.id is null or not (is_admin() or can_view_sheets() or can_finance() or is_owner()) then raise exception 'Not allowed to make quotations.'; end if;
  -- items: title (description), spec lines, qty, one unit price or several price lines (e.g. per size range)
  select coalesce(jsonb_agg(jsonb_build_object(
           'description', left(coalesce(i->>'description', ''), 500),
           'specs', coalesce((select jsonb_agg(left(s #>> '{}', 300) order by sn) from jsonb_array_elements(
                      case when jsonb_typeof(i->'specs') = 'array' then i->'specs' else '[]'::jsonb end) with ordinality u(s, sn)
                      where nullif(trim(s #>> '{}'), '') is not null), '[]'::jsonb),
           'prices', coalesce((select jsonb_agg(jsonb_build_object('label', left(coalesce(x->>'label', ''), 120),
                      'price', round(greatest(0, _num(replace(x->>'price', ',', ''))), 2)) order by xn) from jsonb_array_elements(
                      case when jsonb_typeof(i->'prices') = 'array' then i->'prices' else '[]'::jsonb end) with ordinality w(x, xn)), '[]'::jsonb),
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
    salutation = left(coalesce(p->>'salutation', salutation), 80), intro = left(coalesce(p->>'intro', intro), 600),
    closing = left(coalesce(p->>'closing', closing), 300), sign_name = left(coalesce(p->>'sign_name', sign_name), 80),
    sign_title = left(coalesce(p->>'sign_title', sign_title), 80), sign_phone = left(coalesce(p->>'sign_phone', sign_phone), 40),
    show_total = coalesce((p->>'show_total')::boolean, show_total), copied_from = left(coalesce(p->>'copied_from', copied_from), 40),
    chat = case when jsonb_typeof(p->'chat') = 'array' then (select coalesce(jsonb_agg(x order by n), '[]'::jsonb) from
             (select x, n from jsonb_array_elements(p->'chat') with ordinality t(x, n) order by n desc limit 40) z) else chat end,
    updated_at = now()
  where id = q.id returning * into q;
  return q;
end $$;

drop policy if exists quotations_read on quotations;
create policy quotations_read on quotations for select using (is_admin() or can_view_sheets() or can_finance() or is_owner());

-- ---------------------------------------------------------------------------- signed-in staff only
revoke all on function my_dept(), is_owner(), can_reports(), save_task(jsonb), set_task_done(uuid, boolean), delete_task(uuid),
  add_order_note(uuid, text, text), delete_order_note(uuid), report_income(date, date, text), report_summary(),
  customer_orders(text), outstanding_customers(), add_agent_memory(text, text), delete_agent_memory(uuid),
  admin_set_provider_key(text, text), agent_keys_set() from public, anon;
grant execute on function my_dept(), is_owner(), can_reports(), save_task(jsonb), set_task_done(uuid, boolean), delete_task(uuid),
  add_order_note(uuid, text, text), delete_order_note(uuid), report_income(date, date, text), report_summary(),
  customer_orders(text), outstanding_customers(), add_agent_memory(text, text), delete_agent_memory(uuid),
  admin_set_provider_key(text, text), agent_keys_set() to authenticated;
