-- PromoSys v0.6.9 - the designer of an order (Order Progress): Isuru, Nadeeja, "From the customer" (the customer's own
-- design) or a designer added later. The list is the company setting "designers"; the Admin, the Owners, the Order Clerk, the Design
-- section (department or design stage permission) choose the designer of an order and add designers.

alter table orders add column if not exists designer text not null default '';
do $$ begin
  if not exists (select 1 from pg_constraint where conname = 'orders_designer_len') then
    alter table orders add constraint orders_designer_len check (length(designer) <= 60);
  end if;
end $$;

insert into app_settings (key, value, version, updated_at, updated_by_name)
values ('designers', '["Isuru", "Nadeeja", "From the customer"]'::jsonb, 1, now(), 'PromoSys')
on conflict (key) do nothing;

create or replace function can_set_designer() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select active and (is_admin or department in ('admin', 'owner', 'order_clerk', 'design') or 'design' = any(stage_permissions))
                     from profiles where id = auth.uid()), false) or is_clerk()
$$;

create or replace function set_order_designer(p_order uuid, p_designer text)
returns orders language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_name text := left(trim(coalesce(p_designer, '')), 60);
begin
  v_me := me();
  if v_me.id is null or not can_set_designer() then raise exception 'Only the Admin, the Order Clerk or the Design section can choose the designer.'; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null then raise exception 'Order not found.'; end if;
  update orders set designer = v_name, activity_at = now(), updated_at = now() where id = p_order returning * into o;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'edited', case when v_name = '' then 'Designer cleared' else 'Designer: ' || v_name end || ' (' || v_me.display_name || ')', v_me.id, v_me.display_name);
  return o;
end $$;
revoke all on function set_order_designer(uuid, text) from public, anon;
grant execute on function set_order_designer(uuid, text) to authenticated;

create or replace function add_designer(p_name text)
returns jsonb language plpgsql security definer set search_path = public as $$
declare v_me profiles; v_list jsonb; v_name text := left(regexp_replace(trim(coalesce(p_name, '')), '\s+', ' ', 'g'), 60);
begin
  v_me := me();
  if v_me.id is null or not can_set_designer() then raise exception 'Only the Admin, the Order Clerk or the Design section can add designers.'; end if;
  if v_name = '' then raise exception 'Type the designer''s name.'; end if;
  select coalesce(value, '[]'::jsonb) into v_list from app_settings where key = 'designers' for update;
  v_list := coalesce(v_list, '[]'::jsonb);
  if exists (select 1 from jsonb_array_elements_text(v_list) x where lower(x) = lower(v_name)) then return v_list; end if;
  if jsonb_array_length(v_list) >= 40 then raise exception 'The list is full (40 designers).'; end if;
  v_list := v_list || to_jsonb(v_name);
  insert into app_settings (key, value, version, updated_at, updated_by_name) values ('designers', v_list, 1, now(), v_me.display_name)
  on conflict (key) do update set value = excluded.value, version = app_settings.version + 1, updated_at = now(), updated_by_name = v_me.display_name;
  return v_list;
end $$;
revoke all on function add_designer(text) from public, anon;
grant execute on function add_designer(text) to authenticated;
