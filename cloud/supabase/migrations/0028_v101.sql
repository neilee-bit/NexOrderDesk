-- PromoSys 1.0.1
-- 1) Daily schedule → Complete: the whole order goes to Completed (every remaining section is marked done, noted as
--    "Completed from the daily schedule"). Only the Admin, the Production Manager, or someone who gives the Final approval.
-- 2) Order types (sheet formats) can be shared by anyone who makes order sheets, so a format looks the same on every PC.

create or replace function can_complete_orders() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select active and (is_admin or department = 'production_manager' or 'final_approval' = any (stage_permissions))
                   from profiles where id = auth.uid()), false)
$$;
revoke all on function can_complete_orders() from public, anon;
grant execute on function can_complete_orders() to authenticated;

create or replace function complete_order(p_order uuid) returns orders language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_stages text[]; s text; n int := 0;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Not signed in.'; end if;
  if not can_complete_orders() then raise exception 'Only the Admin, the Production Manager or Final approval can complete an order.'; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null or o.status <> 'approved' then raise exception 'Order is not in production.'; end if;
  if o.production_status = 'completed' then return o; end if;
  v_stages := _order_stages(p_order);
  foreach s in array coalesce(v_stages, array[]::text[]) loop
    if not exists (select 1 from stage_events where order_id = p_order and stage_key = s) then
      insert into stage_events (order_id, stage_key, done_by, done_by_name, auto, note)
      values (p_order, s, v_me.id, v_me.display_name, true, 'Completed from the daily schedule');
      n := n + 1;
    end if;
  end loop;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'stage_done', 'Completed from the daily schedule (' || n || ' section' || case when n = 1 then '' else 's' end || ')', v_me.id, v_me.display_name);
  perform _recompute_progress(p_order);
  select * into o from orders where id = p_order;
  if o.production_status <> 'completed' then
    update orders set production_status = 'completed', completed_at = coalesce(completed_at, now()), current_stage = null where id = p_order;
    select * into o from orders where id = p_order;
  end if;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (p_order, 'completed', 'Order #' || o.order_number || ' completed from the daily schedule by ' || v_me.display_name,
          v_me.id, v_me.display_name, case when o.created_by <> v_me.id then o.created_by end);
  return o;
end $$;
revoke all on function complete_order(uuid) from public, anon;
grant execute on function complete_order(uuid) to authenticated;

create or replace function share_order_types(p_types jsonb) returns integer language plpgsql security definer set search_path = public as $$
declare v_me profiles; v jsonb; t jsonb; merged jsonb; n int := 0;
begin
  v_me := me();
  if v_me.id is null or not coalesce(v_me.active, false) or not (is_clerk() or v_me.is_admin or coalesce(v_me.can_view_sheets, false)) then
    raise exception 'Only people who make order sheets share order types.';
  end if;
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
