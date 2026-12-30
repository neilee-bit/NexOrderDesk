-- PromoSys 1.0.4
-- 1) Order approval is ONE company switch (Admin > Company & backups > Order flow) with the approver chosen there, OFF by
--    default. It replaces the old "Approval before printing" option and the per-person tick of 1.0.3.
-- 2) Reports: the total quantity of DTF-layout orders (CAP, skirt, apron ...) is the DTF "Qty" box.

insert into app_settings (key, value) values ('order_approval', '{"enabled": false, "approver": "", "approver_name": ""}'::jsonb)
on conflict (key) do update set value = excluded.value, updated_at = now();
update profiles set can_approve_orders = false where can_approve_orders;
update orders set approval_state = '' where approval_state = 'pending';

create or replace function _approval_on() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select (value->>'enabled')::boolean from app_settings where key = 'order_approval'), false)
$$;

-- the chosen approver (null: nobody chosen - the Admins approve)
create or replace function _approver_id() returns uuid language sql stable security definer set search_path = public as $$
  select p.id from profiles p join app_settings s on s.key = 'order_approval'
   where p.id::text = s.value->>'approver' and p.active limit 1
$$;

create or replace function can_approve_orders() returns boolean language sql stable security definer set search_path = public as $$
  select _approval_on() and (auth.uid() = _approver_id() or is_admin())
$$;

-- the Admin turns order approval on / off and picks the approver; turning it off releases the waiting orders
create or replace function set_order_approval(p_on boolean, p_user uuid default null) returns int
language plpgsql security definer set search_path = public as $$
declare v_me profiles; v_name text := ''; n int := 0;
begin
  v_me := me();
  if not is_admin() then raise exception 'Only the Admin can change order approval.'; end if;
  if p_user is not null then
    select display_name into v_name from profiles where id = p_user and active;
    if v_name is null then raise exception 'Choose an active person as the approver.'; end if;
  end if;
  insert into app_settings (key, value, updated_by_name)
  values ('order_approval', jsonb_build_object('enabled', coalesce(p_on, false), 'approver', coalesce(p_user::text, ''), 'approver_name', coalesce(v_name, '')), v_me.display_name)
  on conflict (key) do update set value = excluded.value, updated_at = now(), updated_by_name = excluded.updated_by_name;
  if not coalesce(p_on, false) then
    update orders set approval_state = '' where approval_state = 'pending';
    get diagnostics n = row_count;
  end if;
  return n;
end $$;

create or replace function public.approve_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_pdf_path text, p_file_name text)
returns orders language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_ver int; v_wf workflows; v_expected text; v_stages text[]; v_wait boolean := _approval_on(); a profiles;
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

  o := _order_header(o, p_order - 'expected_updated_at' - 'workflow_key' - 'workflow_stages');
  if coalesce(o.order_number, '') = '' then raise exception 'Enter the order number before approving.'; end if;
  if exists (select 1 from orders x where x.id <> o.id and x.status in ('approved', 'submitted') and lower(trim(x.order_number)) = lower(trim(o.order_number))) then
    raise exception 'Order number % is already used - it was used before for this order: %', o.order_number, (select coalesce(nullif(x.order_name, ''), '(no name)') || coalesce(' (' || nullif(x.customer, '') || ')', '') from orders x where x.id <> o.id and x.status in ('approved', 'submitted') and lower(trim(x.order_number)) = lower(trim(o.order_number)) limit 1);
  end if;

  select * into v_wf from workflows where key = nullif(p_order->>'workflow_key', '') and active;
  if v_wf.key is null then select * into v_wf from workflows where o.order_type_id = any (order_types) and active order by sort limit 1; end if;
  if v_wf.key is null then select * into v_wf from workflows where key = 'full'; end if;
  v_stages := v_wf.stages;

  if jsonb_typeof(p_order->'workflow_stages') = 'array' then
    select array_agg(s order by i) into v_stages
      from jsonb_array_elements_text(p_order->'workflow_stages') with ordinality as t(s, i)
     where s in (select key from stages);
    if v_stages is null or v_stages[1] <> 'order_received' or v_stages[cardinality(v_stages)] <> 'final_approval'
       or cardinality(v_stages) <> (select count(distinct x) from unnest(v_stages) x) then
      v_stages := v_wf.stages;
    end if;
  end if;

  update orders set
    order_number = o.order_number, order_name = o.order_name, customer = o.customer, customer_number = o.customer_number,
    coordinator = o.coordinator, delivery_date = o.delivery_date,
    order_type_id = o.order_type_id, order_type_name = o.order_type_name, layout = o.layout,
    sheet = coalesce(p_sheet, sheet), status = 'approved', approved_at = now(), approved_by = v_me.id,
    approved_by_name = v_me.display_name, pdf_path = nullif(p_pdf_path, ''),
    workflow_key = v_wf.key, workflow_stages = v_stages, updated_at = now(),
    approval_state = case when v_wait then 'pending' else '' end, approval_by = null, approval_by_name = '', approval_at = null, approval_note = '',
    opened_by = null, opened_by_name = '', opened_at = null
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
  values (o.id, 'approved', 'Order #' || o.order_number || ' approved by ' || v_me.display_name || ' (' || v_wf.name || ')'
                            || case when v_wait then ' - waiting for approval' else '' end,
          v_me.id, v_me.display_name, case when o.created_by <> v_me.id then o.created_by end);
  if v_wait then
    -- 1.0.4 the one approver chosen in Admin > Order flow (nobody chosen: the Admins)
    for a in select * from profiles where active and id <> v_me.id
                and (id = _approver_id() or (_approver_id() is null and is_admin)) loop
      insert into order_events (order_id, kind, message, actor, actor_name, for_user)
      values (o.id, 'needs_approval', 'Order #' || o.order_number || ' (' || coalesce(nullif(o.order_name, ''), o.customer, '') || ') is waiting for your approval',
              v_me.id, v_me.display_name, a.id);
    end loop;
  end if;

  select * into o from orders where id = o.id;
  return o;
end $$;

create or replace function decide_approval(p_id uuid, p_ok boolean, p_note text default '') returns orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_note text := left(btrim(coalesce(p_note, '')), 500);
begin
  v_me := me();
  if v_me.id is null or not (v_me.id = _approver_id() or v_me.is_admin) or not v_me.active then raise exception 'Only approvers can approve or decline orders.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null then raise exception 'Order not found.'; end if;
  if o.approval_state <> 'pending' then raise exception 'This order is not waiting for approval any more.'; end if;
  if not p_ok and length(v_note) = 0 then raise exception 'Write why the order is declined.'; end if;
  if p_ok then
    update orders set approval_state = 'approved', approval_by = v_me.id, approval_by_name = v_me.display_name, approval_at = now(),
                      approval_note = v_note, updated_at = now() where id = p_id;
  else
    delete from stage_events where order_id = p_id;
    update orders set approval_state = 'declined', approval_by = v_me.id, approval_by_name = v_me.display_name, approval_at = now(),
                      approval_note = v_note, status = 'declined', decline_reason = 'Not approved by ' || v_me.display_name || ': ' || v_note,
                      declined_at = now(), updated_at = now() where id = p_id;
    perform _recompute_progress(p_id);
  end if;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  select p_id, case when p_ok then 'approval_ok' else 'declined' end,
         'Order #' || o.order_number || case when p_ok then ' approved by ' || v_me.display_name || ' - ready to print'
                                             else ' declined by ' || v_me.display_name || ': ' || v_note end,
         v_me.id, v_me.display_name, u
    from (select distinct u from unnest(array[o.approved_by, o.created_by]) u where u is not null and u <> v_me.id) q;
  select * into o from orders where id = p_id;
  return o;
end $$;

-- the total quantity of an order: the ticked sizes + flags; a DTF-layout order without sizes counts its "Qty" box
create or replace function _order_qty(p_sheet jsonb, p_layout text) returns numeric language sql immutable set search_path = public as $$
  select case when s.q = 0 and coalesce(p_layout, '') = 'Dtf'
              then coalesce(nullif(substring(coalesce(p_sheet->>'dtfQty', '') from '([0-9]+(\.[0-9]+)?)'), '')::numeric, 0)
              else s.q end
    from (select coalesce((select sum(_num(x->>'q'))
                             from jsonb_each(case when jsonb_typeof(p_sheet->'sizes') = 'object' then p_sheet->'sizes' else '{}'::jsonb end) g(k, v),
                                  jsonb_array_elements(case when jsonb_typeof(g.v) = 'array' then g.v else '[]'::jsonb end) x
                            where coalesce((x->>'a')::boolean, false)), 0) + _size_qty(p_sheet, 'flags') as q) s
$$;

create or replace function public.perf_report(p_from date, p_to date)
returns setof jsonb language plpgsql stable security definer set search_path = public as $$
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
    'qty', _order_qty(o.sheet, o.layout),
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

-- the daily schedule counts DTF orders too
create or replace function public.daily_schedule()
returns table (id uuid, order_number text, order_name text, customer text, material text, item text, order_type text, qty integer, ocd date,
               delivery date, stage text, production_status text, order_type_name text, print_methods text, layout text)
language sql stable set search_path = public as $$
  select o.id, o.order_number, o.order_name, o.customer,
    coalesce((select string_agg(distinct initcap(lower(trim(m->>'material'))), ' / ')
                from jsonb_array_elements(case when jsonb_typeof(o.sheet->'materials') = 'array' then o.sheet->'materials' else '[]'::jsonb end) m
               where trim(coalesce(m->>'material', '')) not in ('', '-')), '') as material,
    case o.layout when 'Flags' then 'Flag' when 'Jacket' then 'Jacket' when 'Dtf' then 'DTF print'
                  when 'Bottoms' then coalesce(nullif(trim(o.sheet->>'bottomType'), ''), 'Bottom') else 'T-shirt' end as item,
    case when o.print_methods ~* 'embroid' then 'EMB' when o.print_methods ~* 'dtf' or o.layout = 'Dtf' then 'DTF'
         when o.print_methods ~* 'sublim' then 'SUBP' when o.print_methods ~* 'screen' then 'SCREEN'
         else upper(left(o.order_type_name, 12)) end as order_type,
    _order_qty(o.sheet, o.layout)::int as qty,
    (coalesce(o.approved_at, o.created_at) at time zone 'Asia/Colombo')::date as ocd,
    o.delivery_date as delivery,
    coalesce(o.current_stage, '') as stage, o.production_status::text, o.order_type_name, o.print_methods, o.layout::text
  from orders o
  where o.status = 'approved' and o.production_status <> 'completed'
    and coalesce(o.sheet->>'archived', '') = ''
  order by o.delivery_date nulls last, o.order_number
$$;

revoke all on function _approver_id() from public, anon;
revoke all on function set_order_approval(boolean, uuid) from public, anon;
revoke all on function _order_qty(jsonb, text) from public, anon;
grant execute on function _approver_id(), can_approve_orders(), set_order_approval(boolean, uuid), _order_qty(jsonb, text) to authenticated;
