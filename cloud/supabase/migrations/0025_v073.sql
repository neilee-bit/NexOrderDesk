-- v0.7.3 problem reports and feature requests (sidebar bug icon): everyone sends, the Admin reads all and answers.
create table if not exists feedback_reports (
  id uuid primary key default gen_random_uuid(),
  kind text not null default 'bug' check (kind in ('bug', 'request')),
  title text not null check (length(title) between 1 and 120),
  details text not null default '' check (length(details) <= 4000),
  section text not null default '' check (length(section) <= 40),
  app_version text not null default '' check (length(app_version) <= 20),
  picture text not null default '' check (length(picture) <= 80),
  status text not null default 'open' check (status in ('open', 'planned', 'done', 'wontfix')),
  admin_note text not null default '' check (length(admin_note) <= 1000),
  created_by uuid not null default auth.uid() references profiles(id) on delete cascade,
  created_by_name text not null default '',
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create index if not exists feedback_reports_created_idx on feedback_reports (created_at desc);
create index if not exists feedback_reports_by_idx on feedback_reports (created_by);
alter table feedback_reports enable row level security;

drop policy if exists feedback_select on feedback_reports;
create policy feedback_select on feedback_reports for select to authenticated using (created_by = (select auth.uid()) or (select is_admin()));
drop policy if exists feedback_insert on feedback_reports;
create policy feedback_insert on feedback_reports for insert to authenticated with check (created_by = (select auth.uid()) and status = 'open' and admin_note = '');
drop policy if exists feedback_update on feedback_reports;
create policy feedback_update on feedback_reports for update to authenticated using ((select is_admin())) with check ((select is_admin()));
drop policy if exists feedback_delete on feedback_reports;
create policy feedback_delete on feedback_reports for delete to authenticated using ((select is_admin()) or (created_by = (select auth.uid()) and status = 'open'));

-- the name filled in by the server, and the Admin told about a new report
create or replace function _feedback_before() returns trigger language plpgsql security definer set search_path = public as $$
begin
  if tg_op = 'INSERT' then
    new.created_by_name := coalesce((select display_name from profiles where id = new.created_by), '');
  end if;
  new.updated_at := now();
  return new;
end $$;
drop trigger if exists feedback_before on feedback_reports;
create trigger feedback_before before insert or update on feedback_reports for each row execute function _feedback_before();

revoke all on function _feedback_before() from public, anon, authenticated;

-- ---------------------------------------------------------------- v0.7.3 approval before printing
-- "Finance first" becomes "Approval before printing": when it is on, every order the Order Clerk approves (her own and the
-- Marketing orders) waits until the approver (one person the Admin picks from Finance / the Owners; the Admin always can)
-- approves it. Only then can it be printed / saved as PDF and go into production. Off: printing right after submitting.
alter table orders add column if not exists print_approved_at timestamptz;
alter table orders add column if not exists print_approved_by uuid references profiles(id) on delete set null;
alter table orders add column if not exists print_approved_by_name text not null default '';
-- what the Order Clerk changed on a Marketing order before approving it (shown to Marketing and the approver)
alter table orders add column if not exists clerk_changes jsonb not null default '[]'::jsonb;
create index if not exists orders_print_approved_idx on orders (print_approved_at desc) where print_approved_at is not null;

create or replace function print_approver() returns uuid language sql stable security definer set search_path = public as $$
  select nullif(value->>'Approver', '')::uuid from app_settings where key = 'finance_first'
$$;

create or replace function can_approve_print() returns boolean language sql stable security definer set search_path = public as $$
  select is_admin() or coalesce(auth.uid() = print_approver(), false)
      or (print_approver() is null and (can_finance() or is_owner()))
$$;

create or replace function _orders_finance_hold() returns trigger language plpgsql security definer set search_path = public as $$
begin
  if new.status = 'approved' and old.status is distinct from 'approved' then
    new.finance_hold := finance_first_on() and new.print_approved_at is null;
  end if;
  if new.status <> 'approved' or new.print_approved_at is not null then new.finance_hold := false; end if;
  if old.status = 'approved' and new.status = 'approved' and old.finance_status = 'rejected' and new.finance_status = 'rejected'
     and new.sheet is distinct from old.sheet and is_clerk() then
    new.finance_status := 'pending'; new.finance_note := ''; new.activity_at := now();
  end if;
  return new;
end $$;

create or replace function approve_for_print(p_order uuid) returns orders language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Not signed in.'; end if;
  if not can_approve_print() then raise exception 'Only the approver chosen by the Admin can approve orders for printing.'; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null or o.status <> 'approved' then raise exception 'The Order Clerk has not approved this order yet.'; end if;
  if o.print_approved_at is not null then return o; end if;
  update orders set print_approved_at = now(), print_approved_by = v_me.id, print_approved_by_name = v_me.display_name,
                    finance_hold = false, activity_at = now(), updated_at = now()
   where id = p_order returning * into o;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'print_approved', 'Approved for printing by ' || v_me.display_name, v_me.id, v_me.display_name);
  return o;
end $$;

create or replace function set_print_approver(p_user uuid) returns jsonb language plpgsql security definer set search_path = public as $$
declare v_me profiles; v_name text := ''; v jsonb;
begin
  v_me := me();
  if v_me.id is null or not v_me.is_admin then raise exception 'Only the Admin can change this.'; end if;
  if p_user is not null then
    select display_name into v_name from profiles where id = p_user and active;
    if v_name is null then raise exception 'Choose an active user.'; end if;
  end if;
  select coalesce(value, '{}'::jsonb) into v from app_settings where key = 'finance_first';
  v := coalesce(v, jsonb_build_object('Enabled', true)) || jsonb_build_object('Approver', coalesce(p_user::text, ''), 'ApproverName', coalesce(v_name, ''));
  insert into app_settings (key, value, version, updated_at, updated_by_name) values ('finance_first', v, 1, now(), v_me.display_name)
  on conflict (key) do update set value = excluded.value, version = app_settings.version + 1, updated_at = now(), updated_by_name = v_me.display_name;
  return v;
end $$;

-- keeps the approver when switching on / off (the old version replaced the whole value)
create or replace function set_finance_first(p_on boolean) returns integer language plpgsql security definer set search_path = public as $$
declare v_me profiles; v_n int := 0; v jsonb;
begin
  v_me := me();
  if v_me.id is null or not v_me.is_admin then raise exception 'Only the Admin can change this.'; end if;
  select coalesce(value, '{}'::jsonb) into v from app_settings where key = 'finance_first';
  v := coalesce(v, '{}'::jsonb) || jsonb_build_object('Enabled', p_on);
  insert into app_settings (key, value, version, updated_at, updated_by_name) values ('finance_first', v, 1, now(), v_me.display_name)
  on conflict (key) do update set value = excluded.value, version = app_settings.version + 1, updated_at = now(), updated_by_name = v_me.display_name;
  if not p_on then
    with r as (update orders set finance_hold = false, updated_at = now(), activity_at = now() where finance_hold returning id)
    select count(*) into v_n from r;
  end if;
  return v_n;
end $$;

create or replace function set_clerk_changes(p_order uuid, p_changes jsonb) returns void language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; n int;
begin
  v_me := me();
  if v_me.id is null or not (is_clerk() or v_me.is_admin) then raise exception 'Only the Order Clerk records these changes.'; end if;
  if jsonb_typeof(p_changes) <> 'array' then raise exception 'Changes must be a list.'; end if;
  n := jsonb_array_length(p_changes);
  if n > 80 or length(p_changes::text) > 20000 then raise exception 'Too many changes to record.'; end if;
  select * into o from orders where id = p_order;
  if o.id is null then raise exception 'Order not found.'; end if;
  update orders set clerk_changes = p_changes where id = p_order;
  if n > 0 and o.created_by is distinct from v_me.id then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    values (p_order, 'clerk_changes', 'The Order Clerk changed ' || n || case when n = 1 then ' thing' else ' things' end || ' on #'
            || coalesce(nullif(o.order_number, ''), '—') || ' ' || coalesce(o.order_name, '') || ' - open it to see each change',
            v_me.id, v_me.display_name, o.created_by);
  end if;
end $$;

revoke all on function approve_for_print(uuid), set_print_approver(uuid), set_clerk_changes(uuid, jsonb), can_approve_print(), print_approver() from public, anon;
grant execute on function approve_for_print(uuid), set_print_approver(uuid), set_clerk_changes(uuid, jsonb), can_approve_print(), print_approver() to authenticated;

-- the Order Clerk (or whoever added the order) is told when it is approved for printing
create or replace function _orders_approved_notify() returns trigger language plpgsql security definer set search_path = public as $$
declare v_actor uuid := auth.uid(); v_title text;
begin
  v_title := '#' || coalesce(nullif(new.order_number, ''), '—') || ' ' || coalesce(new.order_name, '')
             || case when coalesce(new.customer, '') <> '' then ' (' || new.customer || ')' else '' end;
  if new.status = 'approved' and old.status is distinct from 'approved' and _is_sublimation(new) then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    select new.id, 'new_sublimation',
           'New sublimation order ' || v_title || case when new.finance_hold then ' - waiting for approval' else '' end,
           v_actor, coalesce(new.approved_by_name, ''), p.id
      from profiles p
     where p.active and p.id is distinct from v_actor
       and (p.department in ('printing', 'design') or p.stage_permissions && array['printing', 'design']::text[]);
  end if;
  if old.finance_hold and not new.finance_hold and new.status = 'approved' then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    select new.id, 'finance_released',
           case when new.print_approved_at is not null then 'Approved for printing - order ' || v_title || ' can be printed now.'
                else 'Order ' || v_title || ' is in production now (approval before printing was switched off). You can print it.' end,
           v_actor, coalesce(nullif(new.print_approved_by_name, ''), new.finance_by_name, ''), u
      from (select unnest(array[coalesce(new.approved_by, new.created_by), case when new.origin = 'marketing' then new.created_by end]) u) x
     where u is not null and u is distinct from v_actor
     group by u;
  end if;
  return null;
end $$;

-- v0.7.3 order types the Order Clerk (or the Admin) adds or renames on her PC are shared with every PC (merged by id).
create or replace function share_order_types(p_types jsonb) returns integer language plpgsql security definer set search_path = public as $$
declare v_me profiles; v jsonb; t jsonb; merged jsonb; n int := 0;
begin
  v_me := me();
  if v_me.id is null or not (is_clerk() or v_me.is_admin) then raise exception 'Only the Order Clerk or the Admin shares order types.'; end if;
  if jsonb_typeof(p_types) <> 'array' or jsonb_array_length(p_types) > 60 or length(p_types::text) > 30000 then raise exception 'Too many order types.'; end if;
  select coalesce(value, '[]'::jsonb) into v from app_settings where key = 'order_types_shared';
  merged := coalesce(v, '[]'::jsonb);
  for t in select * from jsonb_array_elements(p_types) loop
    if coalesce(t->>'Id', '') = '' or coalesce(t->>'Name', '') = '' then continue; end if;
    merged := coalesce((select jsonb_agg(x) from jsonb_array_elements(merged) x where x->>'Id' <> t->>'Id'), '[]'::jsonb)
              || jsonb_build_array(jsonb_build_object('Id', left(t->>'Id', 40), 'Name', left(t->>'Name', 60), 'SheetTitle', left(coalesce(t->>'SheetTitle', ''), 80),
                                                      'AccentHex', left(coalesce(t->>'AccentHex', '#FFC914'), 9), 'Layout', left(coalesce(t->>'Layout', 'Tops'), 20),
                                                      'Icon', left(coalesce(t->>'Icon', 'tshirt'), 30)));
    n := n + 1;
  end loop;
  insert into app_settings (key, value, version, updated_at, updated_by_name) values ('order_types_shared', merged, 1, now(), v_me.display_name)
  on conflict (key) do update set value = excluded.value, version = app_settings.version + 1, updated_at = now(), updated_by_name = v_me.display_name;
  return n;
end $$;
revoke all on function share_order_types(jsonb) from public, anon;
grant execute on function share_order_types(jsonb) to authenticated;
