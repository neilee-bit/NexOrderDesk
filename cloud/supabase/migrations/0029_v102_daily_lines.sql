-- PromoSys 1.0.2  Personalized Daily Lines
-- The Admin keeps a list of lines for one person (Admin → Users & Permissions → right-click a user → Add Daily Lines).
-- That person sees one of them per day on Home: the same line all day, a different one each day, none repeated until every
-- line was shown, then the rotation starts again. Each person has their own list; the lines are only reached through the
-- functions below (no direct table access).

create table if not exists user_daily_lines (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references profiles(id) on delete cascade,
  body text not null check (length(btrim(body)) between 1 and 500),
  position int not null default 0,
  created_by uuid references profiles(id) on delete set null,
  created_by_name text not null default '',
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);
create index if not exists user_daily_lines_user on user_daily_lines (user_id, position);
alter table user_daily_lines enable row level security;
revoke all on user_daily_lines from anon, authenticated;

create table if not exists user_daily_line_state (
  user_id uuid primary key references profiles(id) on delete cascade,
  shown uuid[] not null default '{}',
  today_line uuid,
  today date
);
alter table user_daily_line_state enable row level security;
revoke all on user_daily_line_state from anon, authenticated;

-- the Admin: one person's lines, in order
create or replace function admin_daily_lines(p_user uuid)
returns table (line_id uuid, line_body text, line_position int, line_by text, line_updated timestamptz)
language plpgsql stable security definer set search_path = public as $$
begin
  if not is_admin() then raise exception 'Only the Admin can manage daily lines.'; end if;
  return query select l.id, l.body, l.position, l.created_by_name, l.updated_at
               from user_daily_lines l where l.user_id = p_user order by l.position, l.created_at;
end $$;

-- the Admin: saves one person's whole list (lines that are kept keep their place in the rotation)
create or replace function admin_set_daily_lines(p_user uuid, p_lines jsonb) returns int
language plpgsql security definer set search_path = public as $$
declare v_me profiles; e jsonb; i int := 0; keep uuid[] := '{}'; v_id uuid; v_body text;
begin
  v_me := me();
  if not is_admin() then raise exception 'Only the Admin can manage daily lines.'; end if;
  if not exists (select 1 from profiles where id = p_user) then raise exception 'Unknown user.'; end if;
  if p_lines is null or jsonb_typeof(p_lines) <> 'array' then raise exception 'A list of lines is needed.'; end if;
  if jsonb_array_length(p_lines) > 366 then raise exception 'Up to 366 lines per person.'; end if;
  for e in select value from jsonb_array_elements(p_lines) loop
    v_body := left(btrim(coalesce(e->>'body', '')), 500);
    if length(v_body) = 0 then continue; end if;
    v_id := null;
    if coalesce(e->>'id', '') ~ '^[0-9a-fA-F-]{36}$' then
      select id into v_id from user_daily_lines where id = (e->>'id')::uuid and user_id = p_user;
    end if;
    if v_id is not null then
      update user_daily_lines set position = i,
             body = v_body,
             created_by = case when body is distinct from v_body then v_me.id else created_by end,
             created_by_name = case when body is distinct from v_body then v_me.display_name else created_by_name end,
             updated_at = case when body is distinct from v_body then now() else updated_at end
       where id = v_id;
    else
      insert into user_daily_lines (user_id, body, position, created_by, created_by_name)
      values (p_user, v_body, i, v_me.id, v_me.display_name) returning id into v_id;
    end if;
    keep := keep || v_id;
    i := i + 1;
  end loop;
  delete from user_daily_lines where user_id = p_user and not (id = any (keep));
  update user_daily_line_state
     set shown = array(select x from unnest(shown) x where x = any (keep)),
         today_line = case when today_line = any (keep) then today_line end
   where user_id = p_user;
  return i;
end $$;

-- the signed-in person: today's line (Sri Lanka date) and who wrote it; nothing when no lines are assigned
create or replace function my_daily_line() returns table (line_id uuid, line_body text, line_by text)
language plpgsql security definer set search_path = public as $$
declare v_uid uuid := auth.uid(); st user_daily_line_state; v_today date := (now() at time zone 'Asia/Colombo')::date; v_pick uuid;
begin
  if v_uid is null or not exists (select 1 from user_daily_lines l where l.user_id = v_uid) then return; end if;
  insert into user_daily_line_state (user_id) values (v_uid) on conflict (user_id) do nothing;
  select * into st from user_daily_line_state s where s.user_id = v_uid for update;
  if st.today = v_today and st.today_line is not null and exists (select 1 from user_daily_lines l where l.id = st.today_line) then
    v_pick := st.today_line;
  else
    select l.id into v_pick from user_daily_lines l
     where l.user_id = v_uid and not (l.id = any (st.shown)) order by l.position, l.created_at limit 1;
    if v_pick is null then                                   -- every line was shown: the rotation starts again
      st.shown := '{}';
      select l.id into v_pick from user_daily_lines l
       where l.user_id = v_uid and l.id is distinct from st.today_line order by l.position, l.created_at limit 1;
      if v_pick is null then select l.id into v_pick from user_daily_lines l where l.user_id = v_uid limit 1; end if;
    end if;
    update user_daily_line_state s set shown = st.shown || v_pick, today_line = v_pick, today = v_today where s.user_id = v_uid;
  end if;
  return query select l.id, l.body, l.created_by_name from user_daily_lines l where l.id = v_pick;
end $$;

revoke all on function admin_daily_lines(uuid) from public, anon;
revoke all on function admin_set_daily_lines(uuid, jsonb) from public, anon;
revoke all on function my_daily_line() from public, anon;
grant execute on function admin_daily_lines(uuid) to authenticated;
grant execute on function admin_set_daily_lines(uuid, jsonb) to authenticated;
grant execute on function my_daily_line() to authenticated;
