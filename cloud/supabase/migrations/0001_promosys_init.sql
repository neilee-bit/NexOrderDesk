-- =====================================================================================================
-- PromoSys Demo v0.1 - online database (Supabase / Postgres)
--
-- Everything the desktop app shares between departments lives here:
--   profiles        users (one per access code) with department, role and section permissions
--   orders          every order sheet (Marketing submissions, Order Clerk approvals, production progress)
--   order_finance   price + advance payment sheet (only Marketing owner, Order Clerk and Admin can read it)
--   stage_events    production stages done, with date / time and who did it
--   order_events    history: submitted, re-submitted, approved, declined, stage done ... (+ messages to Marketing)
--   documents       approved order PDFs (files in the "documents" storage bucket)
--
-- Rules are enforced HERE (not only in the app): row level security decides who can read what, and every
-- change goes through the functions at the bottom (approve, decline, complete stage ...), which check the
-- caller's permissions and the production workflow.
--
-- Future updates: add new migration files (0002_..., 0003_...). Never edit an applied migration.
-- =====================================================================================================

-- ------------------------------------------------------------------ reference data
create table public.departments (
  key        text primary key check (key ~ '^[a-z][a-z0-9_]{1,40}$'),
  name       text not null,
  sort       int  not null default 100,
  created_at timestamptz not null default now()
);

create table public.stages (
  key       text primary key,
  name      text not null,
  seq       int  not null unique,
  skippable boolean not null default false
);

insert into public.departments (key, name, sort) values
  ('admin',              'Admin',               0),
  ('order_clerk',        'Order Clerk',        10),
  ('marketing',          'Marketing',          20),
  ('design',             'Design',             30),
  ('printing',           'Printing',           40),
  ('pressing',           'Sublimation Pressing',50),
  ('production_manager', 'Production Manager', 60);

insert into public.stages (key, name, seq, skippable) values
  ('order_received',       'Order Received',                     1, false),
  ('design',               'Design',                             2, false),
  ('printing',             'Printing (Sublimation Paper)',       3, false),
  ('fabric_cutting',       'Fabric Preparation & Cutting',       4, true),
  ('sublimation_pressing', 'Sublimation Pressing',               5, false),
  ('sewing_bundling',      'Sewing & Bundling',                  6, false),
  ('qc_packing',           'QC & Packing',                       7, false),
  ('final_approval',       'Final Approval by Production Manager', 8, false);

-- ------------------------------------------------------------------ users
create table public.profiles (
  id                uuid primary key references auth.users (id) on delete cascade,
  display_name      text not null,
  department        text not null references public.departments (key),
  is_admin          boolean not null default false,
  can_view_sheets   boolean not null default false,
  can_view_progress boolean not null default true,
  sheet_role        text not null default 'none' check (sheet_role in ('none', 'clerk', 'marketing')),
  can_switch_layout boolean not null default false,
  stage_permissions text[] not null default '{}',
  active            boolean not null default true,
  code_hint         text not null default '',
  created_at        timestamptz not null default now(),
  updated_at        timestamptz not null default now()
);

-- Production Manager sections (the only stages a Production Manager account may complete)
create or replace function public.pm_stage_keys() returns text[]
language sql immutable as $$ select array['fabric_cutting', 'sewing_bundling', 'qc_packing', 'final_approval'] $$;

-- Keeps permissions consistent whatever the app sends:
--  - only real stage keys are kept
--  - a Production Manager account can ONLY hold the Production Manager sections
--  - only a Production Manager account can hold the final approval
--  - the last active admin cannot be removed / deactivated
create or replace function public.profiles_guard() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  new.stage_permissions := coalesce(array(
    select distinct s from unnest(new.stage_permissions) s where s in (select key from stages) order by 1), '{}');
  if new.department = 'production_manager' then
    new.stage_permissions := coalesce(array(
      select s from unnest(new.stage_permissions) s where s = any (pm_stage_keys()) order by 1), '{}');
  else
    new.stage_permissions := coalesce(array(
      select s from unnest(new.stage_permissions) s where s <> 'final_approval' order by 1), '{}');
  end if;
  if new.sheet_role = 'none' then new.can_switch_layout := false; end if;
  if tg_op = 'UPDATE' and old.is_admin and old.active and (not new.is_admin or not new.active) then
    if not exists (select 1 from profiles p where p.id <> old.id and p.is_admin and p.active) then
      raise exception 'At least one active Admin account must remain.';
    end if;
  end if;
  new.updated_at := now();
  return new;
end $$;

create trigger profiles_guard before insert or update on public.profiles
  for each row execute function public.profiles_guard();

-- ------------------------------------------------------------------ permission helpers (used by policies + functions)
create or replace function public.me() returns public.profiles
language sql stable security definer set search_path = public as $$
  select * from profiles where id = auth.uid() and active
$$;

create or replace function public.is_admin() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select is_admin from profiles where id = auth.uid() and active), false)
$$;

create or replace function public.can_view_sheets() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select is_admin or can_view_sheets from profiles where id = auth.uid() and active), false)
$$;

create or replace function public.can_view_progress() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select is_admin or can_view_progress from profiles where id = auth.uid() and active), false)
$$;

-- Order Clerk layout: clerk role, or permission to switch layouts (Admin-authorised members)
create or replace function public.is_clerk() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select can_view_sheets and (sheet_role = 'clerk' or can_switch_layout)
                   from profiles where id = auth.uid() and active), false)
$$;

create or replace function public.is_marketing() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select can_view_sheets and (sheet_role = 'marketing' or can_switch_layout)
                   from profiles where id = auth.uid() and active), false)
$$;

create or replace function public.has_stage(p_stage text) returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select p_stage = any (stage_permissions) from profiles where id = auth.uid() and active), false)
$$;

-- ------------------------------------------------------------------ orders
create table public.orders (
  id                uuid primary key default gen_random_uuid(),
  order_number      text not null default '',
  order_name        text not null default '',
  customer          text not null default '',
  customer_number   text not null default '',
  coordinator       text not null default '',
  delivery_date     date,
  order_type_id     text not null default '',
  order_type_name   text not null default '',
  layout            text not null default '',
  status            text not null default 'draft' check (status in ('draft', 'submitted', 'approved', 'declined')),
  origin            text not null default 'marketing' check (origin in ('marketing', 'clerk')),
  submit_count      int  not null default 0,
  sheet             jsonb not null default '{}'::jsonb,
  created_by        uuid references public.profiles (id) on delete set null,
  created_by_name   text not null default '',
  submitted_at      timestamptz,
  approved_at       timestamptz,
  approved_by       uuid references public.profiles (id) on delete set null,
  approved_by_name  text not null default '',
  declined_at       timestamptz,
  decline_reason    text not null default '',
  current_stage     text references public.stages (key),
  production_status text not null default 'none' check (production_status in ('none', 'in_production', 'awaiting_final', 'completed')),
  completed_at      timestamptz,
  pdf_path          text,
  activity_at       timestamptz not null default now(),   -- latest submission / edit: sorts the Order Clerk list
  created_at        timestamptz not null default now(),
  updated_at        timestamptz not null default now()
);
create unique index orders_approved_number on public.orders (lower(order_number))
  where status = 'approved' and order_number <> '';
create index orders_status_activity on public.orders (status, activity_at);
create index orders_created_by on public.orders (created_by);
create index orders_updated on public.orders (updated_at);

create table public.order_finance (
  order_id   uuid primary key references public.orders (id) on delete cascade,
  price      text not null default '',
  advance    jsonb not null default '{}'::jsonb,
  updated_at timestamptz not null default now()
);

create table public.stage_events (
  id           bigint generated always as identity primary key,
  order_id     uuid not null references public.orders (id) on delete cascade,
  stage_key    text not null references public.stages (key),
  done_at      timestamptz not null default now(),
  done_by      uuid references public.profiles (id) on delete set null,
  done_by_name text not null default '',
  auto         boolean not null default false,
  note         text not null default '',
  unique (order_id, stage_key)
);

create table public.order_events (
  id         bigint generated always as identity primary key,
  order_id   uuid not null references public.orders (id) on delete cascade,
  kind       text not null,          -- submitted, resubmitted, approved, declined, stage_done, stage_undone, edited
  message    text not null default '',
  actor      uuid references public.profiles (id) on delete set null,
  actor_name text not null default '',
  for_user   uuid references public.profiles (id) on delete set null,   -- notification for this user (Marketing)
  read_at    timestamptz,
  created_at timestamptz not null default now()
);
create index order_events_order on public.order_events (order_id, created_at);
create index order_events_for_user on public.order_events (for_user) where read_at is null;

create table public.documents (
  id              uuid primary key default gen_random_uuid(),
  order_id        uuid not null references public.orders (id) on delete cascade,
  kind            text not null default 'approved_order_pdf',
  file_name       text not null,
  storage_path    text not null,
  version         int  not null default 1,
  created_by      uuid references public.profiles (id) on delete set null,
  created_by_name text not null default '',
  created_at      timestamptz not null default now()
);
create index documents_order on public.documents (order_id);

-- ------------------------------------------------------------------ row level security (read access)
alter table public.departments   enable row level security;
alter table public.stages        enable row level security;
alter table public.profiles      enable row level security;
alter table public.orders        enable row level security;
alter table public.order_finance enable row level security;
alter table public.stage_events  enable row level security;
alter table public.order_events  enable row level security;
alter table public.documents     enable row level security;

create policy departments_read on public.departments for select to authenticated using (true);
create policy departments_admin_insert on public.departments for insert to authenticated with check (public.is_admin());
create policy departments_admin_update on public.departments for update to authenticated using (public.is_admin()) with check (public.is_admin());
create policy stages_read on public.stages for select to authenticated using (true);

create policy profiles_read on public.profiles for select to authenticated
  using (id = auth.uid() or public.is_admin());
create policy profiles_admin_update on public.profiles for update to authenticated
  using (public.is_admin()) with check (public.is_admin());

create policy orders_read on public.orders for select to authenticated using (
  public.is_admin()
  or (public.is_clerk() and status <> 'draft')
  or (created_by = auth.uid() and public.can_view_sheets())
  or (public.can_view_progress() and status = 'approved')
);

create policy finance_read on public.order_finance for select to authenticated using (
  public.is_admin() or public.is_clerk()
  or exists (select 1 from public.orders o where o.id = order_id and o.created_by = auth.uid())
);

create policy stage_events_read on public.stage_events for select to authenticated using (
  exists (select 1 from public.orders o where o.id = order_id)
);

create policy order_events_read on public.order_events for select to authenticated using (
  public.is_admin() or public.is_clerk() or for_user = auth.uid()
  or exists (select 1 from public.orders o where o.id = order_id and o.created_by = auth.uid())
);

create policy documents_read on public.documents for select to authenticated using (
  public.is_admin() or public.is_clerk() or public.can_view_progress()
);

-- ------------------------------------------------------------------ internal: production progress
create or replace function public._recompute_progress(p_order uuid) returns void
language plpgsql security definer set search_path = public as $$
declare v_next text; v_left int;
begin
  select s.key into v_next from stages s
   where not exists (select 1 from stage_events e where e.order_id = p_order and e.stage_key = s.key)
   order by s.seq limit 1;
  select count(*) into v_left from stages s
   where not exists (select 1 from stage_events e where e.order_id = p_order and e.stage_key = s.key);
  update orders set
    current_stage     = v_next,
    production_status = case when v_next is null then 'completed'
                             when v_next = 'final_approval' and v_left = 1 then 'awaiting_final'
                             else 'in_production' end,
    completed_at      = case when v_next is null then coalesce(completed_at, now()) else null end,
    updated_at        = now()
  where id = p_order;
end $$;

create or replace function public._order_header(o public.orders, p jsonb) returns public.orders
language plpgsql immutable as $$
begin
  if p ? 'order_number'    then o.order_number    := left(trim(coalesce(p->>'order_number', '')), 60); end if;
  if p ? 'order_name'      then o.order_name      := left(trim(coalesce(p->>'order_name', '')), 200); end if;
  if p ? 'customer'        then o.customer        := left(trim(coalesce(p->>'customer', '')), 200); end if;
  if p ? 'customer_number' then o.customer_number := left(trim(coalesce(p->>'customer_number', '')), 60); end if;
  if p ? 'coordinator'     then o.coordinator     := left(trim(coalesce(p->>'coordinator', '')), 120); end if;
  if p ? 'delivery_date'   then o.delivery_date   := nullif(p->>'delivery_date', '')::date; end if;
  if p ? 'order_type_id'   then o.order_type_id   := coalesce(p->>'order_type_id', ''); end if;
  if p ? 'order_type_name' then o.order_type_name := coalesce(p->>'order_type_name', ''); end if;
  if p ? 'layout'          then o.layout          := coalesce(p->>'layout', ''); end if;
  return o;
end $$;

-- ------------------------------------------------------------------ Marketing: save / submit
-- p_submit = false keeps a draft (only visible to its owner); true sends it to the Order Clerk.
create or replace function public.save_marketing_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_finance jsonb, p_submit boolean)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_was text; v_kind text;
begin
  v_me := me();
  if v_me.id is null or not is_marketing() then raise exception 'Only Marketing can submit orders from the Marketing layout.'; end if;

  if p_id is not null then select * into o from orders where id = p_id for update; end if;
  if o.id is null then
    insert into orders (id, status, origin, created_by, created_by_name)
    values (coalesce(p_id, gen_random_uuid()), 'draft', 'marketing', v_me.id, v_me.display_name)
    returning * into o;
  elsif o.created_by is distinct from v_me.id then
    raise exception 'This order belongs to another user.';
  elsif o.status = 'approved' then
    raise exception 'Order is already approved and can no longer be changed.';
  end if;

  v_was := o.status;
  -- Marketing only sends the order type (header fields are filled by the Order Clerk)
  o := _order_header(o, jsonb_build_object(
         'order_type_id', p_order->>'order_type_id', 'order_type_name', p_order->>'order_type_name', 'layout', p_order->>'layout'));
  if coalesce(o.coordinator, '') = '' then o.coordinator := v_me.display_name; end if;

  update orders set
    order_type_id = o.order_type_id, order_type_name = o.order_type_name, layout = o.layout, coordinator = o.coordinator,
    sheet = coalesce(p_sheet, sheet),
    status = case when p_submit then 'submitted' else status end,
    submit_count = submit_count + case when p_submit then 1 else 0 end,
    submitted_at = case when p_submit then now() else submitted_at end,
    decline_reason = case when p_submit then '' else decline_reason end,
    activity_at = now(), updated_at = now()
  where id = o.id;

  insert into order_finance (order_id, price, advance, updated_at)
  values (o.id, left(coalesce(p_finance->>'price', ''), 120), coalesce(p_finance->'advance', '{}'::jsonb), now())
  on conflict (order_id) do update set price = excluded.price, advance = excluded.advance, updated_at = now();

  if p_submit then
    v_kind := case when v_was in ('submitted', 'declined') or o.submit_count > 0 then 'resubmitted' else 'submitted' end;
    insert into order_events (order_id, kind, message, actor, actor_name)
    values (o.id, v_kind, case when v_kind = 'resubmitted' then 'Order corrected and sent again' else 'New order sent to the Order Clerk' end,
            v_me.id, v_me.display_name);
  end if;

  select * into o from orders where id = o.id;
  return o;
end $$;

-- ------------------------------------------------------------------ Order Clerk: approve / decline
-- p_id = null: the Order Clerk's own new order (approved straight away).
create or replace function public.approve_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_pdf_path text, p_file_name text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_ver int;
begin
  v_me := me();
  if v_me.id is null or not is_clerk() then raise exception 'Only the Order Clerk can approve orders.'; end if;

  if p_id is not null then select * into o from orders where id = p_id for update; end if;
  if o.id is null then
    insert into orders (id, status, origin, submit_count, submitted_at, created_by, created_by_name)
    values (coalesce(p_id, gen_random_uuid()), 'submitted', 'clerk', 1, now(), v_me.id, v_me.display_name)
    returning * into o;
  elsif o.status <> 'submitted' then
    raise exception 'Only submitted orders can be approved (this order is %).', o.status;
  end if;

  o := _order_header(o, p_order);
  if coalesce(o.order_number, '') = '' then raise exception 'Enter the order number before approving.'; end if;
  if exists (select 1 from orders x where x.id <> o.id and x.status = 'approved' and lower(x.order_number) = lower(o.order_number)) then
    raise exception 'Order number % is already used by another approved order.', o.order_number;
  end if;

  update orders set
    order_number = o.order_number, order_name = o.order_name, customer = o.customer, customer_number = o.customer_number,
    coordinator = o.coordinator, delivery_date = o.delivery_date,
    order_type_id = o.order_type_id, order_type_name = o.order_type_name, layout = o.layout,
    sheet = coalesce(p_sheet, sheet), status = 'approved', approved_at = now(), approved_by = v_me.id,
    approved_by_name = v_me.display_name, decline_reason = '', pdf_path = nullif(p_pdf_path, ''), updated_at = now()
  where id = o.id;

  -- production starts: "Order Received" is done by the approval
  insert into stage_events (order_id, stage_key, done_by, done_by_name, auto, note)
  values (o.id, 'order_received', v_me.id, v_me.display_name, true, 'Approved by the Order Clerk')
  on conflict (order_id, stage_key) do nothing;
  perform _recompute_progress(o.id);

  if coalesce(p_pdf_path, '') <> '' then
    select coalesce(max(version), 0) + 1 into v_ver from documents where order_id = o.id;
    insert into documents (order_id, file_name, storage_path, version, created_by, created_by_name)
    values (o.id, coalesce(nullif(p_file_name, ''), 'Order_' || o.order_number || '.pdf'), p_pdf_path, v_ver, v_me.id, v_me.display_name);
  end if;

  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (o.id, 'approved', 'Order #' || o.order_number || ' approved by ' || v_me.display_name, v_me.id, v_me.display_name,
          case when o.created_by <> v_me.id then o.created_by end);

  select * into o from orders where id = o.id;
  return o;
end $$;

-- Order Clerk corrects an approved order (Edit + Submit): header + sheet updated, new PDF version kept,
-- production progress is not touched.
create or replace function public.update_approved_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_pdf_path text, p_file_name text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_ver int;
begin
  v_me := me();
  if v_me.id is null or not is_clerk() then raise exception 'Only the Order Clerk can change approved orders.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null or o.status <> 'approved' then raise exception 'Order is not approved.'; end if;
  o := _order_header(o, p_order);
  if coalesce(o.order_number, '') = '' then raise exception 'The order number cannot be empty.'; end if;
  if exists (select 1 from orders x where x.id <> o.id and x.status = 'approved' and lower(x.order_number) = lower(o.order_number)) then
    raise exception 'Order number % is already used by another approved order.', o.order_number;
  end if;
  update orders set
    order_number = o.order_number, order_name = o.order_name, customer = o.customer, customer_number = o.customer_number,
    coordinator = o.coordinator, delivery_date = o.delivery_date, sheet = coalesce(p_sheet, sheet),
    pdf_path = coalesce(nullif(p_pdf_path, ''), pdf_path), updated_at = now()
  where id = p_id;
  if coalesce(p_pdf_path, '') <> '' then
    select coalesce(max(version), 0) + 1 into v_ver from documents where order_id = p_id;
    insert into documents (order_id, file_name, storage_path, version, created_by, created_by_name)
    values (p_id, coalesce(nullif(p_file_name, ''), 'Order_' || o.order_number || '.pdf'), p_pdf_path, v_ver, v_me.id, v_me.display_name);
  end if;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_id, 'edited', 'Approved order corrected by ' || v_me.display_name, v_me.id, v_me.display_name);
  select * into o from orders where id = p_id;
  return o;
end $$;

create or replace function public.decline_order(p_id uuid, p_reason text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders;
begin
  v_me := me();
  if v_me.id is null or not is_clerk() then raise exception 'Only the Order Clerk can decline orders.'; end if;
  if coalesce(trim(p_reason), '') = '' then raise exception 'Write the reason for declining, so Marketing can correct the order.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null then raise exception 'Order not found.'; end if;
  if o.status <> 'submitted' then raise exception 'Only submitted orders can be declined (this order is %).', o.status; end if;

  update orders set status = 'declined', declined_at = now(), decline_reason = left(trim(p_reason), 2000), updated_at = now()
  where id = p_id;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (p_id, 'declined', left(trim(p_reason), 2000), v_me.id, v_me.display_name, o.created_by);
  select * into o from orders where id = p_id;
  return o;
end $$;

-- next free order number (numeric order numbers only) - suggestion for the Order Clerk
create or replace function public.suggest_order_number() returns int
language sql stable security definer set search_path = public as $$
  select coalesce(max(order_number::bigint), 0)::int + 1 from orders
   where status = 'approved' and order_number ~ '^[0-9]{1,9}$'
$$;

-- ------------------------------------------------------------------ production: complete a stage
-- Rules:
--   * the stage must be one of the caller's sections (Admin assigns them)
--   * stages are done in order; Fabric Preparation & Cutting may be skipped: Sublimation Pressing only needs
--     stages 1-3, and when it is done Fabric Preparation & Cutting is completed automatically too
--   * the final approval (Production Manager only) needs stages 1-7 and completes the order
create or replace function public.complete_stage(p_order uuid, p_stage text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_seq int; v_missing text;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Not signed in.'; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null or o.status <> 'approved' then raise exception 'Order is not in production.'; end if;
  if o.production_status = 'completed' then raise exception 'Order is already completed.'; end if;
  select seq into v_seq from stages where key = p_stage;
  if v_seq is null then raise exception 'Unknown section %.', p_stage; end if;
  if not has_stage(p_stage) then raise exception 'Your account cannot complete this section.'; end if;
  if p_stage = 'final_approval' and v_me.department <> 'production_manager' then
    raise exception 'Only the Production Manager can give the final approval.';
  end if;
  if exists (select 1 from stage_events where order_id = p_order and stage_key = p_stage) then
    raise exception 'This section is already done.';
  end if;

  select string_agg(s.name, ', ' order by s.seq) into v_missing from stages s
   where s.seq < v_seq
     and not (p_stage = 'sublimation_pressing' and s.key = 'fabric_cutting')
     and not exists (select 1 from stage_events e where e.order_id = p_order and e.stage_key = s.key);
  if v_missing is not null then raise exception 'Waiting for: %', v_missing; end if;

  insert into stage_events (order_id, stage_key, done_by, done_by_name)
  values (p_order, p_stage, v_me.id, v_me.display_name);
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'stage_done', (select name from stages where key = p_stage) || ' done', v_me.id, v_me.display_name);

  if p_stage = 'sublimation_pressing'
     and not exists (select 1 from stage_events where order_id = p_order and stage_key = 'fabric_cutting') then
    insert into stage_events (order_id, stage_key, done_by, done_by_name, auto, note)
    values (p_order, 'fabric_cutting', v_me.id, v_me.display_name, true, 'Completed automatically with Sublimation Pressing');
  end if;

  perform _recompute_progress(p_order);
  if p_stage = 'final_approval' then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    values (p_order, 'completed', 'Order #' || o.order_number || ' completed - final approval OK', v_me.id, v_me.display_name,
            case when o.created_by <> v_me.id then o.created_by end);
  end if;
  select * into o from orders where id = p_order;
  return o;
end $$;

-- Admin: undo the most recent stage (mistakes during testing). Order Received cannot be undone.
create or replace function public.undo_last_stage(p_order uuid)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_last stage_events;
begin
  v_me := me();
  if v_me.id is null or not v_me.is_admin then raise exception 'Only an Admin can undo a section.'; end if;
  select e.* into v_last from stage_events e join stages s on s.key = e.stage_key
   where e.order_id = p_order and e.stage_key <> 'order_received' and not e.auto
   order by s.seq desc limit 1;
  if v_last.id is null then raise exception 'Nothing to undo.'; end if;
  delete from stage_events where id = v_last.id;
  if v_last.stage_key = 'sublimation_pressing' then
    delete from stage_events where order_id = p_order and stage_key = 'fabric_cutting' and auto;
  end if;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'stage_undone', (select name from stages where key = v_last.stage_key) || ' undone by Admin', v_me.id, v_me.display_name);
  perform _recompute_progress(p_order);
  select * into o from orders where id = p_order;
  return o;
end $$;

create or replace function public.mark_events_read(p_ids bigint[]) returns void
language sql security definer set search_path = public as $$
  update order_events set read_at = now() where id = any (p_ids) and for_user = auth.uid() and read_at is null
$$;

-- Marketing: delete an own draft / declined order that will not be resubmitted
create or replace function public.delete_my_order(p_id uuid) returns void
language plpgsql security definer set search_path = public as $$
begin
  if not is_marketing() then raise exception 'Not allowed.'; end if;
  delete from orders where id = p_id and created_by = auth.uid() and status in ('draft', 'declined');
  if not found then raise exception 'Only your own draft or declined orders can be deleted.'; end if;
end $$;

-- ------------------------------------------------------------------ function access: signed-in users only
revoke all on function public.save_marketing_order(uuid, jsonb, jsonb, jsonb, boolean) from public, anon;
revoke all on function public.approve_order(uuid, jsonb, jsonb, text, text) from public, anon;
revoke all on function public.decline_order(uuid, text) from public, anon;
revoke all on function public.update_approved_order(uuid, jsonb, jsonb, text, text) from public, anon;
revoke all on function public.suggest_order_number() from public, anon;
revoke all on function public.complete_stage(uuid, text) from public, anon;
revoke all on function public.undo_last_stage(uuid) from public, anon;
revoke all on function public.mark_events_read(bigint[]) from public, anon;
revoke all on function public.delete_my_order(uuid) from public, anon;
revoke all on function public._recompute_progress(uuid) from public, anon, authenticated;
revoke all on function public._order_header(public.orders, jsonb) from public, anon, authenticated;
revoke all on function public.profiles_guard() from public, anon, authenticated;
revoke all on function public.me() from public, anon;

grant execute on function public.save_marketing_order(uuid, jsonb, jsonb, jsonb, boolean) to authenticated;
grant execute on function public.approve_order(uuid, jsonb, jsonb, text, text) to authenticated;
grant execute on function public.decline_order(uuid, text) to authenticated;
grant execute on function public.update_approved_order(uuid, jsonb, jsonb, text, text) to authenticated;
grant execute on function public.suggest_order_number() to authenticated;
grant execute on function public.complete_stage(uuid, text) to authenticated;
grant execute on function public.undo_last_stage(uuid) to authenticated;
grant execute on function public.mark_events_read(bigint[]) to authenticated;
grant execute on function public.delete_my_order(uuid) to authenticated;
grant execute on function public.me() to authenticated;

-- tables: read through RLS; writes only through the functions above (and admin profile / department edits)
revoke insert, update, delete on public.orders, public.order_finance, public.stage_events, public.order_events, public.documents
  from anon, authenticated;
revoke insert, delete on public.profiles from authenticated;
revoke delete on public.departments from authenticated;
revoke insert, update, delete on public.stages from authenticated;
revoke all on public.departments, public.stages, public.profiles, public.orders, public.order_finance,
  public.stage_events, public.order_events, public.documents from anon;

-- ------------------------------------------------------------------ file storage (private buckets)
insert into storage.buckets (id, name, public, file_size_limit) values
  ('sheet-assets', 'sheet-assets', false, 26214400),   -- pictures on order sheets (by content hash)
  ('documents',    'documents',    false, 52428800),   -- approved order PDFs
  ('attachments',  'attachments',  false, 52428800)    -- advance payment sheet files / PDFs
on conflict (id) do nothing;

create policy storage_read on storage.objects for select to authenticated using (
  (bucket_id = 'sheet-assets' and public.can_view_sheets())
  or (bucket_id = 'documents' and (public.can_view_sheets() or public.can_view_progress()))
  or (bucket_id = 'attachments' and (public.is_admin() or public.is_clerk() or public.is_marketing()))
);
create policy storage_insert on storage.objects for insert to authenticated with check (
  (bucket_id = 'sheet-assets' and public.can_view_sheets())
  or (bucket_id = 'documents' and (public.is_clerk() or public.is_admin()))
  or (bucket_id = 'attachments' and (public.is_clerk() or public.is_marketing() or public.is_admin()))
);
create policy storage_update on storage.objects for update to authenticated using (
  (bucket_id = 'sheet-assets' and public.can_view_sheets())
  or (bucket_id = 'documents' and (public.is_clerk() or public.is_admin()))
  or (bucket_id = 'attachments' and (public.is_clerk() or public.is_marketing() or public.is_admin()))
);
