-- PromoSys v0.6.10
-- 1. "Finance first" (company setting finance_first, ON): an order the Order Clerk approves while Finance has not checked its
--    price / advance waits for Finance (orders.finance_hold): it is not printed, not in Active orders / Order Progress and no
--    section can be completed. FIN. OK releases it and tells the Order Clerk. The Admin can switch the setting off (waiting
--    orders are then released). A corrected (rejected) order goes back to Finance.
-- 2. New sublimation order approved by the Order Clerk: the Printing and Design sections are told.
-- 3. Cloud copies (mirror/...) of pictures and payment slips stored on the company server: small copies for PromoSys
--    outside the company, kept 90 days.

alter table orders add column if not exists finance_hold boolean not null default false;
create index if not exists orders_finance_hold on orders (finance_hold) where finance_hold;

insert into app_settings (key, value, version, updated_at, updated_by_name)
values ('finance_first', '{"Enabled": true}'::jsonb, 1, now(), 'PromoSys')
on conflict (key) do nothing;

create or replace function finance_first_on() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select (value->>'Enabled')::boolean from app_settings where key = 'finance_first'), true)
$$;

-- hold / release (before update): approval while Finance has not said OK -> hold; FIN. OK -> release;
-- the Order Clerk corrects a rejected order -> Finance checks it again
create or replace function _orders_finance_hold() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.status = 'approved' and old.status is distinct from 'approved' then
    new.finance_hold := finance_first_on() and coalesce(new.finance_status, '') in ('pending', 'rejected');
  end if;
  if new.finance_status = 'approved' or new.status <> 'approved' then new.finance_hold := false; end if;
  if old.status = 'approved' and new.status = 'approved' and old.finance_status = 'rejected' and new.finance_status = 'rejected'
     and new.sheet is distinct from old.sheet and is_clerk() then
    new.finance_status := 'pending'; new.finance_note := ''; new.activity_at := now();
  end if;
  return new;
end $$;
drop trigger if exists orders_finance_hold on orders;
create trigger orders_finance_hold before update on orders for each row execute function _orders_finance_hold();

create or replace function _is_sublimation(o orders) returns boolean
language sql stable set search_path = public as $$
  select coalesce(o.print_methods, '') ilike '%sublim%'
      or o.workflow_key in ('cut_print', 'print_press')
      or 'sublimation_pressing' = any (coalesce(o.workflow_stages, '{}'::text[]))
$$;

-- after update: tell people
create or replace function _orders_approved_notify() returns trigger
language plpgsql security definer set search_path = public as $$
declare v_actor uuid := auth.uid(); v_title text;
begin
  v_title := '#' || coalesce(nullif(new.order_number, ''), '—') || ' ' || coalesce(new.order_name, '')
             || case when coalesce(new.customer, '') <> '' then ' (' || new.customer || ')' else '' end;
  -- a new order in production that is sublimation: Printing + Design
  if new.status = 'approved' and old.status is distinct from 'approved' and _is_sublimation(new) then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    select new.id, 'new_sublimation',
           'New sublimation order ' || v_title || case when new.finance_hold then ' - waiting for Finance' else '' end,
           v_actor, coalesce(new.approved_by_name, ''), p.id
      from profiles p
     where p.active and p.id is distinct from v_actor
       and (p.department in ('printing', 'design') or p.stage_permissions && array['printing', 'design']::text[]);
  end if;
  -- FIN. OK released a waiting order: the Order Clerk who approved it
  if old.finance_hold and not new.finance_hold and new.status = 'approved' then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    select new.id, 'finance_released',
           case when new.finance_status = 'approved' then 'FIN. OK - order ' || v_title || ' is in production now. You can print it.'
                else 'Order ' || v_title || ' is in production now (Finance first was switched off). You can print it.' end,
           v_actor, coalesce(new.finance_by_name, ''), u
      from (select coalesce(new.approved_by, new.created_by) u) x
     where u is not null and u is distinct from v_actor;
  end if;
  return null;
end $$;
drop trigger if exists orders_zz_approved_notify on orders;
create trigger orders_zz_approved_notify after update on orders for each row execute function _orders_approved_notify();

-- no section can be completed while the order waits for Finance
create or replace function _stage_events_finance_hold() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.stage_key <> 'order_received' and exists (select 1 from orders where id = new.order_id and finance_hold) then
    raise exception 'This order is waiting for Finance (price / advance check) - it is not in production yet.';
  end if;
  return new;
end $$;
drop trigger if exists stage_events_finance_hold on stage_events;
create trigger stage_events_finance_hold before insert on stage_events for each row execute function _stage_events_finance_hold();

-- the Admin switches "Finance first" on / off; off releases the waiting orders
create or replace function set_finance_first(p_on boolean) returns integer
language plpgsql security definer set search_path = public as $$
declare v_me profiles; v_n int := 0;
begin
  v_me := me();
  if v_me.id is null or not v_me.is_admin then raise exception 'Only the Admin can change this.'; end if;
  insert into app_settings (key, value, version, updated_at, updated_by_name)
  values ('finance_first', jsonb_build_object('Enabled', p_on), 1, now(), v_me.display_name)
  on conflict (key) do update set value = excluded.value, version = app_settings.version + 1, updated_at = now(), updated_by_name = v_me.display_name;
  if not p_on then
    with r as (update orders set finance_hold = false, updated_at = now(), activity_at = now() where finance_hold returning id)
    select count(*) into v_n from r;
  end if;
  return v_n;
end $$;
revoke all on function set_finance_first(boolean) from public, anon;
grant execute on function set_finance_first(boolean) to authenticated;

-- ---------------------------------------------------------------- 3. cloud copies, kept 90 days
create policy storage_mirror_delete on storage.objects for delete to authenticated
  using (bucket_id in ('sheet-assets', 'attachments') and name like 'mirror/%'
         and coalesce(updated_at, created_at) < now() - interval '90 days'
         and exists (select 1 from public.profiles where id = auth.uid() and active));

insert into app_settings (key, value, version, updated_at, updated_by_name)
values ('mirror_cleanup', '{"At": "2000-01-01T00:00:00Z"}'::jsonb, 1, now(), 'PromoSys')
on conflict (key) do nothing;

-- once a day (the first PC that asks): the cloud copies older than 90 days, for the PC to delete
create or replace function mirror_expired(p_limit int default 500)
returns table (bucket text, name text)
language plpgsql security definer set search_path = public, storage as $$
declare v_last timestamptz;
begin
  if not exists (select 1 from profiles where id = auth.uid() and active) then return; end if;
  select (value->>'At')::timestamptz into v_last from app_settings where key = 'mirror_cleanup' for update;
  if v_last is not null and v_last > now() - interval '20 hours' then return; end if;
  update app_settings set value = jsonb_build_object('At', now()), updated_at = now() where key = 'mirror_cleanup';
  return query
    select o.bucket_id::text, o.name::text from storage.objects o
     where o.bucket_id in ('sheet-assets', 'attachments') and o.name like 'mirror/%'
       and coalesce(o.updated_at, o.created_at) < now() - interval '90 days'
     order by coalesce(o.updated_at, o.created_at)
     limit greatest(1, least(p_limit, 2000));
end $$;
revoke all on function mirror_expired(int) from public, anon;
grant execute on function mirror_expired(int) to authenticated;

-- ---------------------------------------------------------------- 4. Finance adds / corrects the customer's phone number (PAYS)
create or replace function finance_set_customer_number(p_order uuid, p_number text)
returns orders language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_num text := left(regexp_replace(trim(coalesce(p_number, '')), '\s+', ' ', 'g'), 40);
begin
  v_me := me();
  if v_me.id is null or not can_finance() then raise exception 'Only Finance or the Admin can change the customer number here.'; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null then raise exception 'Order not found.'; end if;
  if v_num = coalesce(o.customer_number, '') then return o; end if;
  update orders set customer_number = v_num, updated_at = now(), activity_at = now() where id = p_order returning * into o;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (p_order, 'edited', 'Customer number ' || case when v_num = '' then 'removed' else 'set to ' || v_num end || ' by Finance (' || v_me.display_name || ')',
          v_me.id, v_me.display_name, case when o.created_by is distinct from v_me.id then o.created_by end);
  return o;
end $$;
revoke all on function finance_set_customer_number(uuid, text) from public, anon;
grant execute on function finance_set_customer_number(uuid, text) to authenticated;
