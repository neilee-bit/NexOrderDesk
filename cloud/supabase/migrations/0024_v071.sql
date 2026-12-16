-- PromoSys v0.7.1
--   Marketing team: which coordinators are Marketing Team Members (bring in orders and sales). The Order Clerk stays
--   separate even when entering orders for them. Company setting "marketing_team" (list of coordinator names).
--   perf_report: one row per order for the Designer, Marketing and Order advantage reports (Admin, Owners, Finance).

insert into app_settings (key, value, version, updated_at, updated_by_name)
values ('marketing_team', '[]'::jsonb, 1, now(), 'PromoSys')
on conflict (key) do nothing;

create or replace function can_manage_team() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select active and (is_admin or department in ('admin', 'owner', 'order_clerk'))
                     from profiles where id = auth.uid()), false) or is_clerk()
$$;

create or replace function set_marketing_member(p_name text, p_on boolean) returns jsonb
language plpgsql security definer set search_path = public as $$
declare v_me profiles; v_name text := left(trim(coalesce(p_name, '')), 60); v_list jsonb;
begin
  v_me := me();
  if v_me.id is null or not can_manage_team() then raise exception 'Only the Admin, the Owners or the Order Clerk can change the marketing team.'; end if;
  if v_name = '' then raise exception 'Choose a coordinator.'; end if;
  select coalesce(value, '[]'::jsonb) into v_list from app_settings where key = 'marketing_team' for update;
  v_list := coalesce((select jsonb_agg(x order by n) from jsonb_array_elements_text(coalesce(v_list, '[]'::jsonb)) with ordinality t(x, n)
                       where lower(x) <> lower(v_name)), '[]'::jsonb);
  if p_on then
    if jsonb_array_length(v_list) >= 60 then raise exception 'The marketing team is full (60 people).'; end if;
    v_list := v_list || to_jsonb(v_name);
  end if;
  insert into app_settings (key, value, version, updated_at, updated_by_name) values ('marketing_team', v_list, 1, now(), v_me.display_name)
  on conflict (key) do update set value = excluded.value, version = app_settings.version + 1, updated_at = now(), updated_by_name = excluded.updated_by_name;
  return v_list;
end $$;

create or replace function perf_report(p_from date, p_to date) returns setof jsonb
language plpgsql stable security definer set search_path = public as $$
begin
  if not (is_admin() or can_finance() or is_owner()) then raise exception 'Reports are for the Admin, the Owners and Finance.'; end if;
  return query
  with o as (
    select o.*, (coalesce(o.submitted_at, o.created_at) at time zone 'Asia/Colombo')::date as order_date,
           (o.completed_at at time zone 'Asia/Colombo')::date as done_date,
           (select (max(e.done_at) at time zone 'Asia/Colombo')::date from stage_events e where e.order_id = o.id and e.stage_key = 'design') as design_date
      from orders o
     where o.status in ('submitted', 'approved')
  )
  select jsonb_build_object(
    'id', o.id, 'order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer, 'coordinator', o.coordinator,
    'designer', o.designer, 'entered_by', o.created_by_name, 'origin', o.origin, 'order_type', o.order_type_name, 'layout', o.layout,
    'print_methods', o.print_methods, 'status', o.status, 'production_status', o.production_status, 'current_stage', o.current_stage,
    'order_date', o.order_date, 'delivery_date', o.delivery_date, 'completed_on', o.done_date, 'design_done_on', o.design_date,
    'qty', coalesce((select sum(_num(x->>'q'))
                       from jsonb_each(case when jsonb_typeof(o.sheet->'sizes') = 'object' then o.sheet->'sizes' else '{}'::jsonb end) g(k, v),
                            jsonb_array_elements(case when jsonb_typeof(g.v) = 'array' then g.v else '[]'::jsonb end) x
                      where coalesce((x->>'a')::boolean, false)), 0) + _size_qty(o.sheet, 'flags'),
    'big_qty', coalesce((select sum(_num(x->>'q'))
                       from jsonb_each(case when jsonb_typeof(o.sheet->'sizes') = 'object' then o.sheet->'sizes' else '{}'::jsonb end) g(k, v),
                            jsonb_array_elements(case when jsonb_typeof(g.v) = 'array' then g.v else '[]'::jsonb end) x
                      where g.k in ('adultShort', 'adultLong', 'bottom') and coalesce((x->>'a')::boolean, false)
                        and upper(trim(coalesce(x->>'l', ''))) in ('2XL', '3XL', '4XL', '5XL', '6XL', '7XL')), 0),
    'total', coalesce(f.total, 0), 'paid', coalesce(f.paid, 0), 'pending', coalesce(f.pending, 0), 'preview', o.preview)
  from o
  left join order_finance f on f.order_id = o.id
  where o.order_date between p_from and p_to
     or o.done_date between p_from and p_to
     or o.design_date between p_from and p_to
  order by o.order_date desc, o.order_number desc;
end $$;

revoke all on function set_marketing_member(text, boolean), perf_report(date, date), can_manage_team() from public, anon;
grant execute on function set_marketing_member(text, boolean), perf_report(date, date), can_manage_team() to authenticated;

-- ---------------------------------------------------------------- v0.7.1 forgotten orders
-- The Order Clerk, Finance, the Owners and the Admin can close an old order that was finished but never marked done:
-- every open section is recorded as done (automatic, with a note) and the order is completed.
create or replace function can_close_orders() returns boolean
language sql stable security definer set search_path = public as $$
  select is_admin() or can_finance() or is_owner() or is_clerk()
      or coalesce((select active and department = 'order_clerk' from profiles where id = auth.uid()), false)
$$;

create or replace function close_forgotten_order(p_order uuid) returns orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_stages text[]; s text; v_note text;
begin
  v_me := me();
  if v_me.id is null then raise exception 'Not signed in.'; end if;
  if not can_close_orders() then raise exception 'Only the Order Clerk, Finance, the Owners or the Admin can complete a whole order.'; end if;
  select * into o from orders where id = p_order for update;
  if o.id is null or o.status <> 'approved' then raise exception 'Order is not in production.'; end if;
  if o.production_status = 'completed' then return o; end if;
  v_stages := _order_stages(p_order);
  v_note := 'Completed by ' || v_me.display_name || ' (reminder of a forgotten order)';
  foreach s in array v_stages loop
    if not exists (select 1 from stage_events where order_id = p_order and stage_key = s) then
      insert into stage_events (order_id, stage_key, done_by, done_by_name, auto, note) values (p_order, s, v_me.id, v_me.display_name, true, v_note);
    end if;
  end loop;
  insert into order_events (order_id, kind, message, actor, actor_name)
  values (p_order, 'stage_done', 'Every open section marked done - ' || v_note, v_me.id, v_me.display_name);
  perform _recompute_progress(p_order);
  select * into o from orders where id = p_order;
  if o.production_status = 'completed' then
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    values (p_order, 'completed', 'Order #' || o.order_number || ' completed by ' || v_me.display_name, v_me.id, v_me.display_name,
            case when o.created_by <> v_me.id then o.created_by end);
  end if;
  return o;
end $$;

revoke all on function can_close_orders(), close_forgotten_order(uuid) from public, anon;
grant execute on function can_close_orders(), close_forgotten_order(uuid) to authenticated;
