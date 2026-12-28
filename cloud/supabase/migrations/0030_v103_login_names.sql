-- PromoSys 1.0.3  Login names, Admin passwords and "Forgot password?"
--
-- Everyone signs in with a LOGIN NAME built from their name and a serial code (e.g. "kamal-7K2Q") plus their secret:
--   * users: their access code (unchanged: the code stays the password of their account);
--   * Admins: a password the Admin sets (Admin -> Users & Permissions -> Login), long and hard to guess.
-- The app turns the login name into the account's sign-in e-mail with login_lookup(); the secret is checked by Supabase Auth
-- as before. Unknown names get a made-up address, so a wrong name and a wrong secret look the same.
-- Forgot password: a user asks the Admin (request_login_help); an Admin uses the recovery key shown when the password was
-- set (the admin-users function, action "recover"). Older apps (1.0.2) keep signing in with the code alone.

alter table profiles add column if not exists login_name text;
alter table profiles add column if not exists has_password boolean not null default false;
alter table profiles add column if not exists password_set_at timestamptz;
do $$ begin
  if not exists (select 1 from pg_constraint where conname = 'profiles_login_name_format') then
    alter table profiles add constraint profiles_login_name_format check (login_name is null or login_name ~ '^[A-Za-z0-9][A-Za-z0-9._-]{2,40}$');
  end if;
end $$;
create unique index if not exists profiles_login_name_unique on profiles (lower(login_name));

-- "Kamal Perera" -> "kamal-7K2Q": the first name (letters and digits, at most 16) and a 4-character serial code
create or replace function make_login_name(p_display text) returns text
language plpgsql volatile security definer set search_path = public as $$
declare v_base text; v_try text; v_alpha text := '23456789ABCDEFGHJKLMNPQRSTUVWXYZ'; i int;
begin
  v_base := left(regexp_replace(lower(split_part(btrim(coalesce(p_display, '')), ' ', 1)), '[^a-z0-9]', '', 'g'), 16);
  if length(v_base) < 2 then v_base := 'user'; end if;
  loop
    v_try := v_base || '-';
    for i in 1..4 loop v_try := v_try || substr(v_alpha, 1 + floor(random() * 32)::int, 1); end loop;
    exit when not exists (select 1 from profiles where lower(login_name) = lower(v_try));
  end loop;
  return v_try;
end $$;

-- every new account gets a login name (the Admin can change it)
create or replace function profiles_login_name() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.login_name is null or btrim(new.login_name) = '' then new.login_name := make_login_name(new.display_name); end if;
  return new;
end $$;
drop trigger if exists profiles_login_name on profiles;
create trigger profiles_login_name before insert on profiles for each row execute function profiles_login_name();

update profiles set login_name = make_login_name(display_name) where login_name is null;

-- the sign-in e-mail of a login name (anyone may ask; an unknown name gets a made-up address that never signs in)
create or replace function login_lookup(p_name text) returns text
language plpgsql stable security definer set search_path = public, auth, extensions as $$
declare v_email text;
begin
  select u.email into v_email from profiles p join auth.users u on u.id = p.id
   where lower(p.login_name) = lower(btrim(coalesce(p_name, ''))) limit 1;
  return coalesce(v_email, 'n' || left(encode(digest(lower(btrim(coalesce(p_name, ''))), 'sha256'), 'hex'), 24) || '@names.promosys.app');
end $$;

-- "Forgot password?" for users: a note to the Admin (at most one every 15 minutes per person; unknown names do nothing)
create table if not exists login_help_requests (
  id uuid primary key default gen_random_uuid(),
  profile_id uuid not null references profiles(id) on delete cascade,
  created_at timestamptz not null default now(),
  done_at timestamptz,
  done_by uuid references profiles(id) on delete set null
);
create index if not exists login_help_open on login_help_requests (created_at) where done_at is null;
alter table login_help_requests enable row level security;
revoke all on login_help_requests from anon, authenticated;

create or replace function request_login_help(p_name text) returns boolean
language plpgsql security definer set search_path = public as $$
declare v_id uuid;
begin
  select id into v_id from profiles where lower(login_name) = lower(btrim(coalesce(p_name, ''))) and active;
  if v_id is not null and not exists (select 1 from login_help_requests r where r.profile_id = v_id and r.done_at is null and r.created_at > now() - interval '15 minutes') then
    insert into login_help_requests (profile_id) values (v_id);
  end if;
  return true;                                                -- the same answer for every name
end $$;

create or replace function admin_login_requests()
returns table (request_id uuid, user_id uuid, user_name text, user_login text, asked_at timestamptz)
language plpgsql stable security definer set search_path = public as $$
begin
  if not is_admin() then raise exception 'Only the Admin can see sign-in requests.'; end if;
  return query select distinct on (r.profile_id) r.id, p.id, p.display_name, p.login_name, r.created_at
                 from login_help_requests r join profiles p on p.id = r.profile_id
                where r.done_at is null order by r.profile_id, r.created_at desc;
end $$;

create or replace function admin_close_login_request(p_user uuid) returns void
language plpgsql security definer set search_path = public as $$
begin
  if not is_admin() then raise exception 'Only the Admin can do this.'; end if;
  update login_help_requests set done_at = now(), done_by = auth.uid() where profile_id = p_user and done_at is null;
end $$;

-- the Admin changes a login name (name part and serial code); names are unique, upper / lower case do not matter
create or replace function admin_set_login_name(p_user uuid, p_name text) returns text
language plpgsql security definer set search_path = public as $$
declare v text := btrim(coalesce(p_name, ''));
begin
  if not is_admin() then raise exception 'Only the Admin can change login names.'; end if;
  if v !~ '^[A-Za-z0-9][A-Za-z0-9._-]{2,40}$' then
    raise exception 'A login name has 3 to 41 letters, digits, dots, dashes or underscores (no spaces).';
  end if;
  if exists (select 1 from profiles where lower(login_name) = lower(v) and id <> p_user) then
    raise exception 'Someone already has the login name %.', v;
  end if;
  update profiles set login_name = v where id = p_user;
  if not found then raise exception 'Unknown user.'; end if;
  return v;
end $$;

-- the Admin's recovery keys (only the admin-users function reads this table; only a hash is kept)
create table if not exists admin_recovery (
  profile_id uuid primary key references profiles(id) on delete cascade,
  key_hash text not null,
  fails int not null default 0,
  locked_until timestamptz,
  created_at timestamptz not null default now()
);
alter table admin_recovery enable row level security;
revoke all on admin_recovery from anon, authenticated;

-- for the admin-users function only ("recover"): the account behind a login name
create or replace function recovery_profile(p_name text) returns table (id uuid, is_admin boolean, active boolean)
language sql stable security definer set search_path = public as $$
  select p.id, p.is_admin, p.active from profiles p where lower(p.login_name) = lower(btrim(coalesce(p_name, ''))) limit 1
$$;

revoke all on function recovery_profile(text) from public, anon, authenticated;
grant execute on function recovery_profile(text) to service_role;
revoke all on function make_login_name(text) from public, anon, authenticated;
revoke all on function profiles_login_name() from public, anon, authenticated;
revoke all on function login_lookup(text) from public;
revoke all on function request_login_help(text) from public;
revoke all on function admin_login_requests() from public, anon;
revoke all on function admin_close_login_request(uuid) from public, anon;
revoke all on function admin_set_login_name(uuid, text) from public, anon;
grant execute on function login_lookup(text) to anon, authenticated;
grant execute on function request_login_help(text) to anon, authenticated;
grant execute on function admin_login_requests() to authenticated;
grant execute on function admin_close_login_request(uuid) to authenticated;
grant execute on function admin_set_login_name(uuid, text) to authenticated;
