-- =====================================================================================================
-- PromoSys Trial v0.2 - additive upgrade (existing users, orders, progress and documents are kept)
--  * production workflows per order type (T-Shirt / Jacket, Cut and Print, Print and Press, your own)
--  * final approval can be given to any user or section (no longer Production Manager only)
--  * section leaders manage the people of their own department
--  * access switches for Approved Orders, Declined Orders and the order history search
--  * Marketing fills delivery date, order name, customer, phone and coordinator (never the order number)
--  * central settings: default option lists for every PC, company server (local network) storage
--  * conflict check: an order changed by someone else is not overwritten
--  * decline reasons are kept for the Declined Orders history
-- =====================================================================================================

-- ------------------------------------------------------------------ users: new switches
alter table public.profiles add column if not exists can_view_approved boolean not null default false;
alter table public.profiles add column if not exists can_view_declined boolean not null default false;
alter table public.profiles add column if not exists can_view_history  boolean not null default false;
alter table public.profiles add column if not exists is_section_leader boolean not null default false;
update public.profiles set can_view_approved = true, can_view_declined = true
 where is_admin or (can_view_sheets and (sheet_role = 'clerk' or can_switch_layout));
update public.profiles set can_view_history = true where is_admin;

-- permissions are fully customisable now: only unknown stage keys are removed, the last Admin is protected
create or replace function public.profiles_guard() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  new.stage_permissions := coalesce(array(
    select distinct s from unnest(new.stage_permissions) s where s in (select key from stages) order by 1), '{}');
  if new.sheet_role = 'none' then new.can_switch_layout := false; end if;
  if tg_op = 'UPDATE' and old.is_admin and old.active and (not new.is_admin or not new.active) then
    if not exists (select 1 from profiles p where p.id <> old.id and p.is_admin and p.active) then
      raise exception 'At least one active Admin account must remain.';
    end if;
  end if;
  new.updated_at := now();
  return new;
end $$;

create or replace function public.can_view_declined() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select is_admin or can_view_declined from profiles where id = auth.uid() and active), false)
$$;
create or replace function public.can_view_history() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select is_admin or can_view_history from profiles where id = auth.uid() and active), false)
$$;
create or replace function public.my_department() returns text
language sql stable security definer set search_path = public as $$
  select department from profiles where id = auth.uid() and active and is_section_leader
$$;
revoke all on function public.can_view_declined() from public, anon;
revoke all on function public.can_view_history() from public, anon;
revoke all on function public.my_department() from public, anon;
grant execute on function public.can_view_declined() to authenticated;
grant execute on function public.can_view_history() to authenticated;
grant execute on function public.my_department() to authenticated;

-- section leaders see the people of their department
drop policy if exists profiles_read on public.profiles;
create policy profiles_read on public.profiles for select to authenticated
  using (id = auth.uid() or public.is_admin() or (department = public.my_department()));

-- ------------------------------------------------------------------ production stages + workflows
update public.stages set name = 'Paper Printing' where key = 'printing';

create policy stages_admin_insert on public.stages for insert to authenticated with check (public.is_admin());
create policy stages_admin_update on public.stages for update to authenticated using (public.is_admin()) with check (public.is_admin());
grant insert, update on public.stages to authenticated;

create table if not exists public.workflows (
  key                 text primary key check (key ~ '^[a-z][a-z0-9_]{1,40}$'),
  name                text not null,
  stages              text[] not null,                 -- in production order
  order_types         text[] not null default '{}',    -- order type ids that use this workflow automatically
  complete_with_stage text,                            -- e.g. sublimation_pressing: that section's Done also gives the final OK
  sort                int not null default 100,
  active              boolean not null default true,
  updated_at          timestamptz not null default now()
);
alter table public.workflows enable row level security;
create policy workflows_read on public.workflows for select to authenticated using (true);
create policy workflows_admin_insert on public.workflows for insert to authenticated with check (public.is_admin());
create policy workflows_admin_update on public.workflows for update to authenticated using (public.is_admin()) with check (public.is_admin());
create policy workflows_admin_delete on public.workflows for delete to authenticated using (public.is_admin());
grant select, insert, update, delete on public.workflows to authenticated;
revoke all on public.workflows from anon;

insert into public.workflows (key, name, stages, order_types, complete_with_stage, sort) values
  ('full', 'T-Shirt / Jacket',
   array['order_received','design','printing','fabric_cutting','sublimation_pressing','sewing_bundling','qc_packing','final_approval'],
   array['tshirt','jacket','bottoms','shorts'], null, 10),
  ('cut_print', 'Cut and Print',
   array['order_received','design','printing','fabric_cutting','sublimation_pressing','final_approval'],
   array['cutprint'], 'sublimation_pressing', 20),
  ('print_press', 'Print and Press',
   array['order_received','design','printing','sublimation_pressing','final_approval'],
   array['printpress'], 'sublimation_pressing', 30)
on conflict (key) do nothing;

alter table public.orders add column if not exists workflow_key text;
alter table public.orders add column if not exists workflow_stages text[];
update public.orders set workflow_key = 'full',
  workflow_stages = array['order_received','design','printing','fabric_cutting','sublimation_pressing','sewing_bundling','qc_packing','final_approval']
 where workflow_stages is null and status = 'approved';

-- the stages of an order (its workflow), in production order
create or replace function public._order_stages(p_order uuid) returns text[]
language sql stable security definer set search_path = public as $$
  select coalesce(
    (select o.workflow_stages from orders o where o.id = p_order and o.workflow_stages is not null and cardinality(o.workflow_stages) > 0),
    (select array_agg(key order by seq) from stages))
$$;

create or replace function public._recompute_progress(p_order uuid) returns void
language plpgsql security definer set search_path = public as $$
declare v_stages text[]; v_next text; v_left int;
begin
  v_stages := _order_stages(p_order);
  select s into v_next from unnest(v_stages) with ordinality as t(s, i)
   where not exists (select 1 from stage_events e where e.order_id = p_order and e.stage_key = t.s)
   order by i limit 1;
  select count(*) into v_left from unnest(v_stages) s
   where not exists (select 1 from stage_events e where e.order_id = p_order and e.stage_key = s);
  update orders set
    current_stage     = v_next,
    production_status = case when v_next is null then 'completed'
                             when v_next = 'final_approval' and v_left = 1 then 'awaiting_final'
                             else 'in_production' end,
    completed_at      = case when v_next is null then coalesce(completed_at, now()) else null end,
    updated_at        = now()
  where id = p_order;
end $$;

-- Rules:
--  * only the order's own workflow stages, in its order; the user needs that section's permission
--  * a skippable stage (Fabric Preparation & Cutting) is completed automatically when a later stage is done
--  * Final approval: anyone with the final approval permission, after all other stages
--  * workflow "complete_with_stage" (Cut and Print / Print and Press): that section's Done also gives the final OK
create or replace function public.complete_stage(p_order uuid, p_stage text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_stages text[]; v_pos int; v_missing text; v_complete_with text; s text; i int;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Not signed in.'; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null or o.status <> 'approved' then raise exception 'Order is not in production.'; end if;
  if o.production_status = 'completed' then raise exception 'Order is already completed.'; end if;
  v_stages := _order_stages(p_order);
  v_pos := array_position(v_stages, p_stage);
  if v_pos is null then raise exception 'This order''s workflow has no section "%".', coalesce((select name from stages where key = p_stage), p_stage); end if;
  if not has_stage(p_stage) then raise exception 'Your account cannot complete this section.'; end if;
  if exists (select 1 from stage_events where order_id = p_order and stage_key = p_stage) then
    raise exception 'This section is already done.';
  end if;

  select string_agg(st.name, ', ' order by t.i) into v_missing
    from unnest(v_stages) with ordinality as t(s, i) join stages st on st.key = t.s
   where t.i < v_pos and not st.skippable
     and not exists (select 1 from stage_events e where e.order_id = p_order and e.stage_key = t.s);
  if v_missing is not null then raise exception 'Waiting for: %', v_missing; end if;

  -- skippable stages before this one are completed automatically
  for i in 1 .. v_pos - 1 loop
    s := v_stages[i];
    if not exists (select 1 from stage_events where order_id = p_order and stage_key = s) then
      insert into stage_events (order_id, stage_key, done_by, done_by_name, auto, note)
      values (p_order, s, v_me.id, v_me.display_name, true,
              'Completed automatically with ' || (select name from stages where key = p_stage));
    end if;
  end loop;

  insert into stage_events (order_id, stage_key, done_by, done_by_name)
  values (p_order, p_stage, v_me.id, v_me.display_name);
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'stage_done', (select name from stages where key = p_stage) || ' done', v_me.id, v_me.display_name);

  -- Cut and Print / Print and Press: the pressing section's Done is also the final approval
  select complete_with_stage into v_complete_with from workflows where key = o.workflow_key;
  if v_complete_with = p_stage and 'final_approval' = any (v_stages)
     and not exists (select 1 from stage_events where order_id = p_order and stage_key = 'final_approval')
     and not exists (select 1 from unnest(v_stages) x where x <> 'final_approval'
                       and not exists (select 1 from stage_events e where e.order_id = p_order and e.stage_key = x)) then
    insert into stage_events (order_id, stage_key, done_by, done_by_name, auto, note)
    values (p_order, 'final_approval', v_me.id, v_me.display_name, true,
            'Final approval given with ' || (select name from stages where key = p_stage));
  end if;

  perform _recompute_progress(p_order);
  select * into o from orders where id = p_order;
  if o.production_status = 'completed' then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    values (p_order, 'completed', 'Order #' || o.order_number || ' completed - final approval by ' || v_me.display_name,
            v_me.id, v_me.display_name, case when o.created_by <> v_me.id then o.created_by end);
  end if;
  return o;
end $$;

-- ------------------------------------------------------------------ Marketing: header fields (never the order number)
create or replace function public.save_marketing_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_finance jsonb, p_submit boolean)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_was text; v_kind text; v_expected text;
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
  else
    v_expected := p_order->>'expected_updated_at';
    if v_expected is not null and v_expected <> '' and o.updated_at > v_expected::timestamptz + interval '1 millisecond' then
      raise exception 'This order was changed by someone else in the meantime. Close it, open it again and repeat your change.';
    end if;
  end if;

  v_was := o.status;
  o := _order_header(o, (coalesce(p_order, '{}'::jsonb) - 'order_number' - 'expected_updated_at' - 'workflow_key'));
  if coalesce(o.coordinator, '') = '' then o.coordinator := v_me.display_name; end if;

  update orders set
    order_name = o.order_name, customer = o.customer, customer_number = o.customer_number, delivery_date = o.delivery_date,
    order_type_id = o.order_type_id, order_type_name = o.order_type_name, layout = o.layout, coordinator = o.coordinator,
    sheet = coalesce(p_sheet, sheet),
    status = case when p_submit then 'submitted' else status end,
    submit_count = submit_count + case when p_submit then 1 else 0 end,
    submitted_at = case when p_submit then now() else submitted_at end,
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

-- ------------------------------------------------------------------ Order Clerk: approve with a workflow
create or replace function public.approve_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_pdf_path text, p_file_name text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_ver int; v_wf workflows; v_expected text;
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
  else
    v_expected := p_order->>'expected_updated_at';
    if v_expected is not null and v_expected <> '' and o.updated_at > v_expected::timestamptz + interval '1 millisecond' then
      raise exception 'Marketing changed this order while you were checking it. Close it and open it again from Incoming orders.';
    end if;
  end if;

  o := _order_header(o, p_order - 'expected_updated_at' - 'workflow_key');
  if coalesce(o.order_number, '') = '' then raise exception 'Enter the order number before approving.'; end if;
  if exists (select 1 from orders x where x.id <> o.id and x.status = 'approved' and lower(x.order_number) = lower(o.order_number)) then
    raise exception 'Order number % is already used by another approved order.', o.order_number;
  end if;

  -- workflow: chosen by the Order Clerk, else the one of the order type, else T-Shirt / Jacket
  select * into v_wf from workflows where key = nullif(p_order->>'workflow_key', '') and active;
  if v_wf.key is null then select * into v_wf from workflows where o.order_type_id = any (order_types) and active order by sort limit 1; end if;
  if v_wf.key is null then select * into v_wf from workflows where key = 'full'; end if;

  update orders set
    order_number = o.order_number, order_name = o.order_name, customer = o.customer, customer_number = o.customer_number,
    coordinator = o.coordinator, delivery_date = o.delivery_date,
    order_type_id = o.order_type_id, order_type_name = o.order_type_name, layout = o.layout,
    sheet = coalesce(p_sheet, sheet), status = 'approved', approved_at = now(), approved_by = v_me.id,
    approved_by_name = v_me.display_name, pdf_path = nullif(p_pdf_path, ''),
    workflow_key = v_wf.key, workflow_stages = v_wf.stages, updated_at = now()
  where id = o.id;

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
  values (o.id, 'approved', 'Order #' || o.order_number || ' approved by ' || v_me.display_name || ' (' || v_wf.name || ')',
          v_me.id, v_me.display_name, case when o.created_by <> v_me.id then o.created_by end);

  select * into o from orders where id = o.id;
  return o;
end $$;

create or replace function public.update_approved_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_pdf_path text, p_file_name text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_ver int; v_expected text;
begin
  v_me := me();
  if v_me.id is null or not is_clerk() then raise exception 'Only the Order Clerk can change approved orders.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null or o.status <> 'approved' then raise exception 'Order is not approved.'; end if;
  v_expected := p_order->>'expected_updated_at';
  if v_expected is not null and v_expected <> '' and o.updated_at > v_expected::timestamptz + interval '1 millisecond'
     and exists (select 1 from documents d where d.order_id = p_id and d.created_at > v_expected::timestamptz) then
    raise exception 'Someone else saved a new version of this order in the meantime. Close it, open it again and repeat your change.';
  end if;
  o := _order_header(o, p_order - 'expected_updated_at' - 'workflow_key');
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

-- ------------------------------------------------------------------ section leaders
-- A leader changes the sections (Done permissions) of the people in his department - only sections he holds himself.
create or replace function public.leader_update_member(p_user uuid, p_stages text[], p_active boolean)
returns public.profiles
language plpgsql security definer set search_path = public as $$
declare v_me profiles; t profiles;
begin
  v_me := me();
  if v_me.id is null or not v_me.is_section_leader then raise exception 'Only section leaders and the Admin can manage users.'; end if;
  select * into t from profiles where id = p_user for update;
  if t.id is null or t.department <> v_me.department then raise exception 'You can only manage the people of your own department.'; end if;
  if t.is_admin then raise exception 'Admin accounts are managed by the Admin.'; end if;
  update profiles set
    stage_permissions = array(select x from unnest(t.stage_permissions) x where not (x = any (v_me.stage_permissions))
                              union
                              select x from unnest(coalesce(p_stages, '{}')) x where x = any (v_me.stage_permissions)),
    active = case when t.id = v_me.id then t.active else coalesce(p_active, t.active) end
  where id = p_user;
  select * into t from profiles where id = p_user;
  return t;
end $$;
revoke all on function public.leader_update_member(uuid, text[], boolean) from public, anon;
grant execute on function public.leader_update_member(uuid, text[], boolean) to authenticated;
revoke all on function public._order_stages(uuid) from public, anon, authenticated;

-- ------------------------------------------------------------------ declined orders history + history search
drop policy if exists orders_read on public.orders;
create policy orders_read on public.orders for select to authenticated using (
  public.is_admin()
  or (public.is_clerk() and status <> 'draft')
  or (created_by = auth.uid() and public.can_view_sheets())
  or (public.can_view_progress() and status = 'approved')
  or (public.can_view_declined() and declined_at is not null)
  or (public.can_view_history() and status <> 'draft')
);
drop policy if exists documents_read on public.documents;
create policy documents_read on public.documents for select to authenticated using (
  public.is_admin() or public.is_clerk() or public.can_view_progress() or public.can_view_history()
);
create index if not exists orders_declined on public.orders (declined_at) where declined_at is not null;
create index if not exists orders_search_number on public.orders (lower(order_number));

-- ------------------------------------------------------------------ central settings (default options, company server)
create table if not exists public.app_settings (
  key             text primary key,
  value           jsonb not null default '{}'::jsonb,
  version         int not null default 1,
  updated_at      timestamptz not null default now(),
  updated_by_name text not null default ''
);
alter table public.app_settings enable row level security;
create policy app_settings_read on public.app_settings for select to authenticated using (true);
create policy app_settings_admin_insert on public.app_settings for insert to authenticated with check (public.is_admin());
create policy app_settings_admin_update on public.app_settings for update to authenticated using (public.is_admin()) with check (public.is_admin());
grant select, insert, update on public.app_settings to authenticated;
revoke all on public.app_settings from anon;

-- the delete permission for order files was never needed online; files can now live on the company server
