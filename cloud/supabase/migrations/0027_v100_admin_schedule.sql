-- PromoSys 1.0 (2027) - admin tools and the daily production schedule
--   user_presence   when each person last used PromoSys (and which version)
--   admin_users()   every user with the day they were added, their last sign-in and last use (Admin only)
--   client_errors   errors people hit in the app (who, where, when) - the Admin reads them
--   admin_audit     a log of every change to users, departments, stages, workflows and settings (who changed what)
--   daily_schedule()  the unfinished orders for the printed daily production schedule

-- ---------------------------------------------------------------- presence
create table if not exists public.user_presence (
  user_id      uuid primary key references public.profiles (id) on delete cascade,
  last_seen_at timestamptz not null default now(),
  app_version  text not null default ''
);
alter table public.user_presence enable row level security;
drop policy if exists presence_admin_read on public.user_presence;
create policy presence_admin_read on public.user_presence for select using (is_admin());

create or replace function public.touch_presence(p_version text default '')
returns void language plpgsql security definer set search_path = public as $$
begin
  if auth.uid() is null then return; end if;
  insert into user_presence (user_id, last_seen_at, app_version) values (auth.uid(), now(), left(coalesce(p_version, ''), 20))
  on conflict (user_id) do update set last_seen_at = now(), app_version = excluded.app_version;
end $$;
revoke all on function public.touch_presence(text) from public, anon;
grant execute on function public.touch_presence(text) to authenticated;

create or replace function public.admin_users()
returns table (id uuid, display_name text, department text, is_admin boolean, active boolean, created_at timestamptz,
               last_sign_in_at timestamptz, last_seen_at timestamptz, app_version text, avatar text)
language plpgsql stable security definer set search_path = public, auth as $$
begin
  if not is_admin() then raise exception 'Only the Admin can see this.'; end if;
  return query
    select p.id, p.display_name, p.department, p.is_admin, p.active, coalesce(u.created_at, p.created_at),
           u.last_sign_in_at, pr.last_seen_at, coalesce(pr.app_version, ''), coalesce(p.avatar, '')
      from profiles p
      left join auth.users u on u.id = p.id
      left join user_presence pr on pr.user_id = p.id
     order by coalesce(pr.last_seen_at, u.last_sign_in_at, p.created_at) desc nulls last;
end $$;
revoke all on function public.admin_users() from public, anon;
grant execute on function public.admin_users() to authenticated;

-- ---------------------------------------------------------------- errors people hit
create table if not exists public.client_errors (
  id          bigint generated always as identity primary key,
  at          timestamptz not null default now(),
  user_id     uuid references public.profiles (id) on delete set null,
  user_name   text not null default '',
  app_version text not null default '',
  place       text not null default '',
  message     text not null default '',
  detail      text not null default ''
);
create index if not exists client_errors_at on public.client_errors (at desc);
alter table public.client_errors enable row level security;
drop policy if exists client_errors_admin_read on public.client_errors;
create policy client_errors_admin_read on public.client_errors for select using (is_admin());
drop policy if exists client_errors_admin_delete on public.client_errors;
create policy client_errors_admin_delete on public.client_errors for delete using (is_admin());

create or replace function public.report_error(p_place text, p_message text, p_detail text default '', p_version text default '')
returns void language plpgsql security definer set search_path = public as $$
begin
  if auth.uid() is null then return; end if;
  -- at most 30 an hour from one person (a loop of errors never fills the database)
  if (select count(*) from client_errors where user_id = auth.uid() and at > now() - interval '1 hour') >= 30 then return; end if;
  insert into client_errors (user_id, user_name, app_version, place, message, detail)
  values (auth.uid(), coalesce((select display_name from profiles where id = auth.uid()), ''), left(coalesce(p_version, ''), 20),
          left(coalesce(p_place, ''), 120), left(coalesce(p_message, ''), 500), left(coalesce(p_detail, ''), 4000));
  delete from client_errors where at < now() - interval '90 days';
end $$;
revoke all on function public.report_error(text, text, text, text) from public, anon;
grant execute on function public.report_error(text, text, text, text) to authenticated;

-- ---------------------------------------------------------------- change log
create table if not exists public.admin_audit (
  id         bigint generated always as identity primary key,
  at         timestamptz not null default now(),
  actor      uuid,
  actor_name text not null default '',
  tbl        text not null,
  op         text not null,
  target     text not null default '',
  changes    jsonb not null default '{}'::jsonb
);
create index if not exists admin_audit_at on public.admin_audit (at desc);
alter table public.admin_audit enable row level security;
drop policy if exists admin_audit_read on public.admin_audit;
create policy admin_audit_read on public.admin_audit for select using (is_admin());

create or replace function public._audit_change() returns trigger language plpgsql security definer set search_path = public as $$
declare
  o jsonb := case when tg_op in ('UPDATE', 'DELETE') then to_jsonb(old) else '{}'::jsonb end;
  n jsonb := case when tg_op in ('UPDATE', 'INSERT') then to_jsonb(new) else '{}'::jsonb end;
  diff jsonb := '{}'::jsonb; k text; tgt text;
begin
  tgt := coalesce(n->>'display_name', o->>'display_name', n->>'key', o->>'key', n->>'id', o->>'id', '');
  for k in select distinct x from (select jsonb_object_keys(o) x union select jsonb_object_keys(n)) s loop
    continue when k in ('updated_at', 'version', 'avatar');
    if (o->k) is distinct from (n->k) then
      diff := diff || jsonb_build_object(k, jsonb_build_object(
        'from', case when length(coalesce(o->>k, '')) > 120 then to_jsonb('(' || length(o->>k) || ' characters)') else o->k end,
        'to',   case when length(coalesce(n->>k, '')) > 120 then to_jsonb('(' || length(n->>k) || ' characters)') else n->k end));
    end if;
  end loop;
  if tg_op = 'UPDATE' and diff = '{}'::jsonb then return null; end if;
  insert into admin_audit (actor, actor_name, tbl, op, target, changes)
  values (auth.uid(), coalesce((select display_name from profiles where id = auth.uid()), case when auth.uid() is null then 'System' else '' end),
          tg_table_name, lower(tg_op), left(tgt, 120), diff);
  delete from admin_audit where at < now() - interval '365 days';
  return null;
end $$;

do $$
declare t text;
begin
  foreach t in array array['profiles', 'departments', 'stages', 'workflows', 'app_settings'] loop
    execute format('drop trigger if exists _audit on public.%I', t);
    execute format('create trigger _audit after insert or update or delete on public.%I for each row execute function public._audit_change()', t);
  end loop;
end $$;

-- ---------------------------------------------------------------- daily production schedule
create or replace function public.daily_schedule()
returns table (id uuid, order_number text, order_name text, customer text, material text, item text, order_type text, qty int,
               ocd date, delivery date, stage text, production_status text, order_type_name text, print_methods text, layout text)
language sql stable security invoker set search_path = public as $$
  select o.id, o.order_number, o.order_name, o.customer,
    coalesce((select string_agg(distinct initcap(lower(trim(m->>'material'))), ' / ')
                from jsonb_array_elements(case when jsonb_typeof(o.sheet->'materials') = 'array' then o.sheet->'materials' else '[]'::jsonb end) m
               where trim(coalesce(m->>'material', '')) not in ('', '-')), '') as material,
    case o.layout when 'Flags' then 'Flag' when 'Jacket' then 'Jacket' when 'Dtf' then 'DTF print'
                  when 'Bottoms' then coalesce(nullif(trim(o.sheet->>'bottomType'), ''), 'Bottom') else 'T-shirt' end as item,
    case when o.print_methods ~* 'embroid' then 'EMB' when o.print_methods ~* 'dtf' or o.layout = 'Dtf' then 'DTF'
         when o.print_methods ~* 'sublim' then 'SUBP' when o.print_methods ~* 'screen' then 'SCREEN'
         else upper(left(o.order_type_name, 12)) end as order_type,
    (coalesce((select sum(_num(x->>'q'))
                 from jsonb_each(case when jsonb_typeof(o.sheet->'sizes') = 'object' then o.sheet->'sizes' else '{}'::jsonb end) g(k, v),
                      jsonb_array_elements(case when jsonb_typeof(g.v) = 'array' then g.v else '[]'::jsonb end) x
                where coalesce((x->>'a')::boolean, false)), 0)
     + coalesce((select sum(_num(x->>'q'))
                 from jsonb_array_elements(case when jsonb_typeof(o.sheet->'flagSizes') = 'array' then o.sheet->'flagSizes' else '[]'::jsonb end) x), 0))::int as qty,
    (coalesce(o.approved_at, o.created_at) at time zone 'Asia/Colombo')::date as ocd,
    o.delivery_date as delivery,
    coalesce(o.current_stage, '') as stage, o.production_status, o.order_type_name, o.print_methods, o.layout
  from orders o
  where o.status = 'approved' and o.production_status <> 'completed'
    and coalesce(o.sheet->>'archived', '') = ''
  order by o.delivery_date nulls last, o.order_number
$$;
revoke all on function public.daily_schedule() from public, anon;
grant execute on function public.daily_schedule() to authenticated;
