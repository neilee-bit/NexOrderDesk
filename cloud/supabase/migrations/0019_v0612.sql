-- PromoSys v0.6.12 - Tasks as a board: To-do, In Progress, Checking, Done; categories, priorities, the person it is assigned to,
-- manager approval, order inside a column, comments and an activity history. The old "done" tick keeps working.
--
-- Who may do what
--   everyone      : create tasks; see tasks for everyone, for their section, assigned to them or written by them
--   the assignee, the writer and the section it is for: move it between To-do, In Progress and Checking, comment
--   managers      : (Admin, Owners, section leaders) everything above for every task they see, edit any field, approve
--                   (Checking → Done) a task that needs approval, delete
--   writer        : edit / delete their own task

-- ---------------------------------------------------------------------------- columns
alter table tasks add column if not exists status text not null default 'todo';
alter table tasks add column if not exists category text not null default '';
alter table tasks add column if not exists priority text not null default 'medium';
alter table tasks add column if not exists assigned_to uuid references profiles(id) on delete set null;
alter table tasks add column if not exists assigned_name text not null default '';
alter table tasks add column if not exists needs_approval boolean not null default false;
alter table tasks add column if not exists approved_by_name text not null default '';
alter table tasks add column if not exists approved_at timestamptz;
alter table tasks add column if not exists position double precision not null default 0;
alter table tasks add column if not exists updated_at timestamptz not null default now();
alter table tasks add column if not exists comment_count int not null default 0;

do $$ begin
  if not exists (select 1 from pg_constraint where conname = 'tasks_status_check') then
    alter table tasks add constraint tasks_status_check check (status in ('todo', 'in_progress', 'checking', 'done'));
  end if;
  if not exists (select 1 from pg_constraint where conname = 'tasks_priority_check') then
    alter table tasks add constraint tasks_priority_check check (priority in ('low', 'medium', 'high', 'urgent'));
  end if;
  if not exists (select 1 from pg_constraint where conname = 'tasks_category_check') then
    alter table tasks add constraint tasks_category_check check (length(category) <= 40);
  end if;
end $$;

-- the tasks that were there: done → Done, important → High, in the order they were written
update tasks set status = 'done' where done and status <> 'done';
update tasks set priority = 'high' where important and priority = 'medium';
update tasks set position = -extract(epoch from created_at) where position = 0;   -- newest on top
create index if not exists tasks_board on tasks (status, position);
create index if not exists tasks_assigned on tasks (assigned_to) where assigned_to is not null;

-- "done" follows the column (old PCs still read it)
create or replace function _tasks_sync() returns trigger language plpgsql set search_path = public as $$
begin
  new.updated_at := now();
  new.important := new.priority in ('high', 'urgent');
  if tg_op = 'INSERT' or new.status is distinct from old.status then
    new.done := new.status = 'done';
    if new.status = 'done' then
      new.done_at := coalesce(new.done_at, now());
      if coalesce(new.done_by_name, '') = '' then new.done_by_name := coalesce((select display_name from profiles where id = auth.uid()), ''); end if;
    else
      new.done_at := null; new.done_by_name := '';
    end if;
  elsif new.done is distinct from old.done then          -- an old PC ticked it
    new.status := case when new.done then 'done' else 'todo' end;
  end if;
  return new;
end $$;
drop trigger if exists tasks_sync on tasks;
create trigger tasks_sync before insert or update on tasks for each row execute function _tasks_sync();

-- ---------------------------------------------------------------------------- who sees a task
drop policy if exists tasks_read on tasks;
create policy tasks_read on tasks for select using (
  is_admin() or is_owner() or created_by = auth.uid() or assigned_to = auth.uid() or to_department is null or to_department = my_dept());

create or replace function _task_manager(v_me profiles) returns boolean language sql stable as $$
  select coalesce(v_me.is_admin, false) or v_me.department = 'owner' or coalesce(v_me.is_section_leader, false)
$$;
-- the assignee, the writer, the section it is for, or a manager
create or replace function _task_member(v_me profiles, t tasks) returns boolean language sql stable as $$
  select _task_manager(v_me) or t.created_by = v_me.id or t.assigned_to = v_me.id or t.to_department is null or t.to_department = v_me.department
$$;

-- ---------------------------------------------------------------------------- activity and comments
create table if not exists task_activity (
  id bigint generated always as identity primary key,
  task_id uuid not null references tasks(id) on delete cascade,
  kind text not null,                                    -- created, moved, edited, assigned, comment, approved, sent_back
  message text not null default '' check (length(message) <= 2000),
  from_status text,
  to_status text,
  actor_id uuid references profiles(id) on delete set null,
  actor_name text not null default '',
  created_at timestamptz not null default now()
);
create index if not exists task_activity_task on task_activity (task_id, created_at);
alter table task_activity enable row level security;
drop policy if exists task_activity_read on task_activity;
create policy task_activity_read on task_activity for select using (exists (select 1 from tasks t where t.id = task_id));
revoke all on task_activity from anon;
grant select on task_activity to authenticated;

create or replace function _task_log(p_task uuid, p_kind text, p_message text, p_from text, p_to text) returns void
language plpgsql security definer set search_path = public as $$
declare v_me profiles;
begin
  v_me := me();
  insert into task_activity (task_id, kind, message, from_status, to_status, actor_id, actor_name)
  values (p_task, p_kind, left(coalesce(p_message, ''), 2000), p_from, p_to, v_me.id, coalesce(v_me.display_name, ''));
end $$;
revoke all on function _task_log(uuid, text, text, text, text) from public, anon, authenticated;

-- ---------------------------------------------------------------------------- save (new or edit)
drop function if exists save_task(jsonb);
create or replace function save_task(p jsonb) returns tasks
language plpgsql security definer set search_path = public as $$
declare
  v_me profiles; t tasks; old tasks; v_order orders; v_assignee profiles;
  v_id uuid := nullif(p->>'id', '')::uuid;
  v_status text := coalesce(nullif(p->>'status', ''), 'todo');
  v_priority text := coalesce(nullif(p->>'priority', ''), case when coalesce((p->>'important')::boolean, false) then 'high' else 'medium' end);
  v_changes text[] := '{}';
begin
  v_me := me();
  if v_me.id is null then raise exception 'Sign in first.'; end if;
  if nullif(trim(coalesce(p->>'title', '')), '') is null then raise exception 'Write the task.'; end if;
  if v_status not in ('todo', 'in_progress', 'checking', 'done') then raise exception 'Unknown column %.', v_status; end if;
  if v_priority not in ('low', 'medium', 'high', 'urgent') then raise exception 'Unknown priority %.', v_priority; end if;
  if nullif(p->>'order_id', '') is not null then select * into v_order from orders where id = (p->>'order_id')::uuid; end if;
  if nullif(p->>'assigned_to', '') is not null then
    select * into v_assignee from profiles where id = (p->>'assigned_to')::uuid and active;
    if v_assignee.id is null then raise exception 'That person is not an active user.'; end if;
  end if;

  if v_id is null then
    if v_status = 'done' and coalesce((p->>'needs_approval')::boolean, false) and not _task_manager(v_me) then v_status := 'checking'; end if;
    insert into tasks (title, body, to_department, order_id, order_number, priority, category, due_date, assigned_to, assigned_name,
                       needs_approval, status, position, created_by, created_by_name)
    values (left(trim(p->>'title'), 200), left(coalesce(p->>'body', ''), 2000),
            nullif(coalesce(p->>'to_department', ''), ''), v_order.id,
            coalesce(v_order.order_number, left(trim(leading '#' from coalesce(p->>'order_number', '')), 40)),
            v_priority, left(trim(coalesce(p->>'category', '')), 40), nullif(p->>'due_date', '')::date,
            v_assignee.id, coalesce(v_assignee.display_name, ''), coalesce((p->>'needs_approval')::boolean, false),
            v_status, -extract(epoch from clock_timestamp()), v_me.id, v_me.display_name)
    returning * into t;
    perform _task_log(t.id, 'created', '', null, t.status);
    if t.assigned_to is not null then perform _task_log(t.id, 'assigned', t.assigned_name, null, null); end if;
    return t;
  end if;

  select * into old from tasks where id = v_id for update;
  if old.id is null then raise exception 'Task not found - it may have been deleted.'; end if;
  if not (_task_manager(v_me) or old.created_by = v_me.id) then
    raise exception 'Only the person who wrote the task or a manager can change it.';
  end if;
  update tasks set
    title = left(trim(p->>'title'), 200),
    body = left(coalesce(p->>'body', ''), 2000),
    to_department = nullif(coalesce(p->>'to_department', ''), ''),
    order_id = v_order.id,
    order_number = coalesce(v_order.order_number, left(trim(leading '#' from coalesce(p->>'order_number', '')), 40)),
    priority = v_priority,
    category = left(trim(coalesce(p->>'category', '')), 40),
    due_date = nullif(p->>'due_date', '')::date,
    assigned_to = v_assignee.id,
    assigned_name = coalesce(v_assignee.display_name, ''),
    needs_approval = coalesce((p->>'needs_approval')::boolean, old.needs_approval)
  where id = v_id returning * into t;
  if t.title is distinct from old.title then v_changes := array_append(v_changes, 'title'); end if;
  if t.body is distinct from old.body then v_changes := array_append(v_changes, 'details'); end if;
  if t.priority is distinct from old.priority then v_changes := array_append(v_changes, ('priority ' || t.priority)); end if;
  if t.category is distinct from old.category then v_changes := array_append(v_changes, ('category ' || coalesce(nullif(t.category, ''), 'none'))); end if;
  if t.due_date is distinct from old.due_date then v_changes := array_append(v_changes, ('due ' || coalesce(to_char(t.due_date, 'DD Mon'), 'none'))); end if;
  if t.to_department is distinct from old.to_department then v_changes := array_append(v_changes, 'section'); end if;
  if t.order_number is distinct from old.order_number then v_changes := array_append(v_changes, 'order'); end if;
  if t.needs_approval is distinct from old.needs_approval then v_changes := array_append(v_changes, (case when t.needs_approval then 'needs approval' else 'no approval' end)); end if;
  if cardinality(v_changes) > 0 then perform _task_log(t.id, 'edited', array_to_string(v_changes, ', '), null, null); end if;
  if t.assigned_to is distinct from old.assigned_to then perform _task_log(t.id, 'assigned', coalesce(nullif(t.assigned_name, ''), 'nobody'), null, null); end if;
  return t;
end $$;

-- ---------------------------------------------------------------------------- move (drag and drop)
-- p_expected: the column the PC saw (null = do not check). Moved meanwhile by someone else → error, the board reloads.
create or replace function move_task(p_id uuid, p_status text, p_position double precision, p_expected text default null) returns tasks
language plpgsql security definer set search_path = public as $$
declare v_me profiles; t tasks; old tasks;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Sign in first.'; end if;
  if p_status not in ('todo', 'in_progress', 'checking', 'done') then raise exception 'Unknown column %.', p_status; end if;
  select * into old from tasks where id = p_id for update;
  if old.id is null then raise exception 'Task not found - it may have been deleted.'; end if;
  if p_expected is not null and old.status <> p_expected then
    raise exception 'Someone moved this task meanwhile - it is now in %.', initcap(replace(old.status, '_', ' '));
  end if;
  if not _task_member(v_me, old) then raise exception 'This task is for another section.'; end if;
  -- approval: only a manager (or the writer) moves a task that needs approval to Done, or takes it out of Done
  if old.needs_approval and (p_status = 'done' or old.status = 'done') and old.status <> p_status
     and not (_task_manager(v_me) or old.created_by = v_me.id) then
    raise exception 'A manager approves this task: move it to Checking.';
  end if;
  update tasks set status = p_status, position = coalesce(p_position, position),
         approved_by_name = case when p_status = 'done' and old.needs_approval then v_me.display_name when p_status <> 'done' then '' else approved_by_name end,
         approved_at = case when p_status = 'done' and old.needs_approval then now() when p_status <> 'done' then null else approved_at end
   where id = p_id returning * into t;
  if old.status <> p_status then
    perform _task_log(t.id, case when p_status = 'done' and old.needs_approval then 'approved'
                                 when old.status = 'checking' and p_status in ('todo', 'in_progress') then 'sent_back' else 'moved' end,
                      '', old.status, p_status);
  end if;
  return t;
end $$;

-- the old tick (PCs before v0.6.12): Done / To-do through the same rules
create or replace function set_task_done(p_id uuid, p_done boolean) returns tasks
language plpgsql security definer set search_path = public as $$
declare t tasks;
begin
  select * into t from tasks where id = p_id;
  if t.id is null then raise exception 'Task not found.'; end if;
  return move_task(p_id, case when p_done then 'done' else 'todo' end, null, null);
end $$;

create or replace function add_task_comment(p_id uuid, p_text text) returns task_activity
language plpgsql security definer set search_path = public as $$
declare v_me profiles; t tasks; a task_activity;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Sign in first.'; end if;
  if nullif(trim(coalesce(p_text, '')), '') is null then raise exception 'Write the comment.'; end if;
  select * into t from tasks where id = p_id for update;
  if t.id is null then raise exception 'Task not found - it may have been deleted.'; end if;
  if not _task_member(v_me, t) then raise exception 'This task is for another section.'; end if;
  insert into task_activity (task_id, kind, message, actor_id, actor_name)
  values (p_id, 'comment', left(trim(p_text), 2000), v_me.id, v_me.display_name) returning * into a;
  update tasks set comment_count = comment_count + 1 where id = p_id;
  return a;
end $$;

create or replace function delete_task(p_id uuid) returns void
language plpgsql security definer set search_path = public as $$
declare t tasks; v_me profiles;
begin
  v_me := me();
  select * into t from tasks where id = p_id;
  if t.id is null then return; end if;
  if not (_task_manager(v_me) or t.created_by = auth.uid()) then raise exception 'Only the person who wrote the task or a manager can delete it.'; end if;
  delete from tasks where id = p_id;
end $$;

-- the people a task can be assigned to (active users, their section)
create or replace function task_people() returns table (id uuid, display_name text, department text)
language sql stable security definer set search_path = public as $$
  select p.id, p.display_name, p.department from profiles p where p.active and auth.uid() is not null order by p.display_name
$$;

revoke all on function save_task(jsonb), move_task(uuid, text, double precision, text), set_task_done(uuid, boolean),
  add_task_comment(uuid, text), delete_task(uuid), task_people() from public, anon;
grant execute on function save_task(jsonb), move_task(uuid, text, double precision, text), set_task_done(uuid, boolean),
  add_task_comment(uuid, text), delete_task(uuid), task_people() to authenticated;
revoke all on function _task_manager(profiles), _task_member(profiles, tasks), _tasks_sync() from public, anon;
