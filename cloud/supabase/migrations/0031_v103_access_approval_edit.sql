-- PromoSys 1.0.3  passwords people create themselves, Marketing sees its own orders in Payments, search across the payment
-- sections, the Order Clerk approves Marketing orders before FIN. OK, Vice-Admin, copy permission, order approval and
-- "Ask for edit" between Marketing and the Order Clerk.

-- ---------------------------------------------------------------- new permissions on the person
alter table profiles add column if not exists can_copy_sheets boolean not null default false;     -- select / copy text and pictures on sheets
alter table profiles add column if not exists is_vice_admin boolean not null default false;       -- adds users and deletes orders
alter table profiles add column if not exists can_approve_orders boolean not null default false;  -- approves new orders (when approval is on)

create or replace function is_vice_admin() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select (is_admin or is_vice_admin) and active from profiles where id = auth.uid()), false)
$$;

-- ---------------------------------------------------------------- the person's own password (5 to 8 characters, made in the app)
-- After signing in with the access code the app asks for a new password (Supabase Auth keeps it; nobody can read it back).
create or replace function password_created() returns void language plpgsql security definer set search_path = public as $$
begin
  if auth.uid() is null then raise exception 'Not signed in.'; end if;
  update profiles set has_password = true, password_set_at = now() where id = auth.uid();
end $$;
revoke all on function password_created() from public, anon;
grant execute on function password_created() to authenticated;

-- ---------------------------------------------------------------- Vice-Admin deletes orders too
create or replace function admin_delete_order(p_id uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_files jsonb;
begin
  v_me := me();
  if v_me.id is null or not v_me.active or not (v_me.is_admin or v_me.is_vice_admin) then raise exception 'Only the Admin or a Vice-Admin can delete orders.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null then raise exception 'Order not found (it may be deleted already).'; end if;
  select coalesce(jsonb_agg(f), '[]'::jsonb) into v_files from (
    select jsonb_build_object('bucket', 'documents', 'path', d.storage_path) f from documents d where d.order_id = p_id
    union all
    select jsonb_build_object('bucket', 'documents', 'path', o.pdf_path) where coalesce(o.pdf_path, '') <> ''
    union all
    select jsonb_build_object('bucket', 'attachments', 'path', x->>'path')
      from order_finance fi, jsonb_array_elements(case when jsonb_typeof(fi.advance->'files') = 'array' then fi.advance->'files' else '[]'::jsonb end) x
     where fi.order_id = p_id and coalesce(x->>'path', '') <> ''
    union all
    select jsonb_build_object('bucket', 'attachments', 'path', x->>'path')
      from payments p, jsonb_array_elements(case when jsonb_typeof(p.files) = 'array' then p.files else '[]'::jsonb end) x
     where p.order_id = p_id and coalesce(x->>'path', '') <> ''
  ) q;
  delete from orders where id = p_id;
  return jsonb_build_object('order_number', o.order_number, 'order_name', o.order_name, 'files', v_files);
end $$;

-- ---------------------------------------------------------------- Payments: Marketing sees the orders it coordinates
-- A Marketing person (not Admin, Order Clerk or Finance) sees in Payments only orders whose coordinator is their first name
-- ("Risenta" -> coordinator "Risenta", upper / lower case ignored) or that they sent themselves.
create or replace function _pay_own_only() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select not (is_admin or is_vice_admin or can_finance_check or sheet_role = 'clerk' or department in ('finance', 'order_clerk', 'admin'))
                          and (department = 'marketing' or sheet_role = 'marketing')
                     from profiles where id = auth.uid()), false)
$$;

create or replace function _pay_is_mine(p_coordinator text, p_created_by uuid) returns boolean language sql stable security definer set search_path = public as $$
  select p_created_by = auth.uid()
      or lower(btrim(coalesce(p_coordinator, ''))) = (select lower(split_part(btrim(regexp_replace(display_name, '\(.*\)', '')), ' ', 1)) from profiles where id = auth.uid())
$$;

-- p_view 'all' (1.0.3): every payment section at once, for a search; each row says its section
create or replace function payment_orders(p_view text, p_search text default '', p_limit int default 300)
returns jsonb language sql stable set search_path = public as $$
  select coalesce(jsonb_agg(r order by r_sort), '[]'::jsonb) from (
    select jsonb_build_object(
             'id', o.id, 'order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer,
             'customer_number', o.customer_number, 'coordinator', o.coordinator, 'delivery_date', o.delivery_date,
             'status', o.status, 'production_status', o.production_status, 'current_stage', o.current_stage,
             'completed_at', o.completed_at, 'preview', o.preview, 'created_at', o.created_at, 'order_type_name', o.order_type_name,
             'total', coalesce(f.total, 0), 'paid', coalesce(f.paid, 0), 'pending', coalesce(f.pending, 0), 'pay_status', coalesce(f.pay_status, 'unpaid'),
             'full_paid_at', f.full_paid_at, 'full_paid_by_name', coalesce(f.full_paid_by_name, ''),
             'terms', t.terms, 'terms_set', coalesce(f.terms, '') <> '', 'credit_days', t.days, 'credit_limit', t.climit,
             'due_date', case when t.terms = 'credit' then (coalesce(o.completed_at::date, o.delivery_date, o.created_at::date) + t.days) end,
             'adv_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                     from payments p where p.order_id = o.id and p.kind = 'advance' and p.status <> 'rejected'), ''),
             'full_state', coalesce((select case when bool_or(p.status = 'approved') then 'approved' else 'pending' end
                                      from payments p where p.order_id = o.id and p.kind = 'full' and p.status <> 'rejected'), ''),
             'waiting', (select count(*) from payments p where p.order_id = o.id and p.status = 'pending'),
             'section', case when t.terms = 'sample' then 'samples'
                             when coalesce(f.pay_status, '') = 'full' then 'completed'
                             when t.terms = 'credit' then 'credit' else 'pending' end) r,
           case when p_view = 'completed' then extract(epoch from now() - coalesce(f.full_paid_at, now()))
                when p_view = 'credit' then extract(epoch from (coalesce(o.completed_at::date, o.delivery_date, o.created_at::date) + t.days)::timestamp)
                when p_view in ('samples', 'all') then -extract(epoch from o.created_at)
                else extract(epoch from coalesce(o.delivery_date, now()::date)::timestamp) end r_sort
      from orders o left join order_finance f on f.order_id = o.id
      cross join lateral (
        select coalesce(nullif(f.terms, ''), c.pay_terms, 'advance') as terms, coalesce(c.credit_days, 30) as days, coalesce(c.credit_limit, 0) as climit
          from (select 1) one left join lateral (select * from _order_customer(o.customer)) c on c.id is not null) t
     where o.status in ('submitted', 'approved')
       and (not _pay_own_only() or _pay_is_mine(o.coordinator, o.created_by))
       and case p_view
             when 'all' then true
             when 'completed' then coalesce(f.pay_status, '') = 'full' and t.terms <> 'sample'
             when 'credit' then t.terms = 'credit' and coalesce(f.pay_status, 'unpaid') <> 'full'
             when 'samples' then t.terms = 'sample'
             else t.terms = 'advance' and coalesce(f.pay_status, 'unpaid') <> 'full' end
       and (coalesce(p_search, '') = '' or concat_ws(' ', o.order_number, o.order_name, o.customer, o.customer_number, o.coordinator) ilike '%' || p_search || '%')
     order by r_sort
     limit least(greatest(coalesce(p_limit, 300), 1), 1000)
  ) q
$$;

create or replace function payment_history(p_search text default '', p_limit int default 300) returns jsonb
language sql stable set search_path = public as $$
  select coalesce(jsonb_agg(r order by created_at desc), '[]'::jsonb) from (
    select to_jsonb(p) || jsonb_build_object('order_number', o.order_number, 'order_name', o.order_name, 'customer', o.customer,
             'coordinator', o.coordinator, 'finance_status', o.finance_status) r, p.created_at
      from payments p join orders o on o.id = p.order_id
     where (not _pay_own_only() or _pay_is_mine(o.coordinator, o.created_by))
       and (coalesce(p_search, '') = ''
        or concat_ws(' ', o.order_number, o.order_name, o.customer, o.customer_number, p.payment_no::text, p.reference,
                     to_char(p.paid_on, 'YYYY-MM-DD'), to_char(p.paid_on, 'DD-Mon-YY')) ilike '%' || p_search || '%')
     order by p.created_at desc
     limit least(greatest(coalesce(p_limit, 300), 1), 2000)
  ) q
$$;

-- ---------------------------------------------------------------- order approval (Admin turns it on; off by default)
-- When it is on, an order the Order Clerk approves waits for an approver (Admin → Users: "Approves new orders") before
-- production starts and before the Order Clerk can print it. The approver approves or declines it (with a reason).
alter table orders add column if not exists approval_state text not null default '' check (approval_state in ('', 'pending', 'approved', 'declined'));
alter table orders add column if not exists approval_by uuid references profiles(id) on delete set null;
alter table orders add column if not exists approval_by_name text not null default '';
alter table orders add column if not exists approval_at timestamptz;
alter table orders add column if not exists approval_note text not null default '';
create index if not exists orders_approval_pending on orders (approved_at) where approval_state = 'pending';


create or replace function _approval_on() returns boolean language sql stable security definer set search_path = public as $$
  -- approval mode is on while at least one active user has "Approves new orders" ticked (Admin > Users); nobody has it at first
  select exists (select 1 from profiles where can_approve_orders and active)
$$;

create or replace function can_approve_orders() returns boolean language sql stable security definer set search_path = public as $$
  select coalesce((select can_approve_orders and active from profiles where id = auth.uid()), false)
$$;

-- production waits while an order waits for approval (like the Finance hold)
create or replace function _stage_events_approval_hold() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.stage_key <> 'order_received' and exists (select 1 from orders where id = new.order_id and approval_state = 'pending') then
    raise exception 'This order is waiting for approval - it is not in production yet.';
  end if;
  return new;
end $$;
drop trigger if exists stage_events_approval_hold on stage_events;
create trigger stage_events_approval_hold before insert on stage_events for each row execute function _stage_events_approval_hold();

-- approve_order: the Order Clerk may approve a Marketing order before FIN. OK (it then waits for Finance like the Clerk's own
-- orders); with approval on it waits for the approver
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
    for a in select * from profiles where can_approve_orders and active and id <> v_me.id loop
      insert into order_events (order_id, kind, message, actor, actor_name, for_user)
      values (o.id, 'needs_approval', 'Order #' || o.order_number || ' (' || coalesce(nullif(o.order_name, ''), o.customer, '') || ') is waiting for your approval',
              v_me.id, v_me.display_name, a.id);
    end loop;
  end if;

  select * into o from orders where id = o.id;
  return o;
end $$;

-- the orders waiting for approval (approvers and the Admin)
create or replace function approvals_waiting() returns setof orders
language plpgsql stable security definer set search_path = public as $$
begin
  if not (can_approve_orders() or is_admin()) then raise exception 'Only approvers can see orders waiting for approval.'; end if;
  return query select * from orders where approval_state = 'pending' and status = 'approved' order by approved_at;
end $$;

-- approve (production starts, the Order Clerk can print) or decline (back to whoever sent it, with the reason)
create or replace function decide_approval(p_id uuid, p_ok boolean, p_note text default '') returns orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_note text := left(btrim(coalesce(p_note, '')), 500);
begin
  v_me := me();
  if v_me.id is null or not (v_me.can_approve_orders or v_me.is_admin) or not v_me.active then raise exception 'Only approvers can approve or decline orders.'; end if;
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

-- ---------------------------------------------------------------- "Ask for edit": who has a submitted order open
alter table orders add column if not exists opened_by uuid references profiles(id) on delete set null;
alter table orders add column if not exists opened_by_name text not null default '';
alter table orders add column if not exists opened_at timestamptz;

-- the Order Clerk opens / closes a submitted order (the app repeats it every minute while it stays open)
create or replace function set_order_open(p_id uuid, p_open boolean) returns void
language plpgsql security definer set search_path = public as $$
declare v_me profiles;
begin
  v_me := me();
  if v_me.id is null or not is_clerk() then return; end if;
  if p_open then
    update orders set opened_by = v_me.id, opened_by_name = v_me.display_name, opened_at = now()
     where id = p_id and status = 'submitted' and (opened_by is null or opened_by = v_me.id or opened_at < now() - interval '3 minutes');
  else
    update orders set opened_by = null, opened_by_name = '', opened_at = null where id = p_id and opened_by = v_me.id;
  end if;
end $$;

-- Marketing asks the Order Clerk who has it open to close it
create or replace function request_order_edit(p_id uuid) returns text
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders;
begin
  v_me := me();
  select * into o from orders where id = p_id;
  if o.id is null or v_me.id is null or o.created_by <> v_me.id then raise exception 'Only the person who sent the order can ask to edit it.'; end if;
  if o.opened_by is null or o.opened_at < now() - interval '3 minutes' then return 'free'; end if;
  if exists (select 1 from order_events where order_id = p_id and kind = 'edit_request' and for_user = o.opened_by and read_at is null
              and created_at > now() - interval '2 minutes') then return 'asked'; end if;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (p_id, 'edit_request', v_me.display_name || ' asks to edit order ' || coalesce(nullif(o.order_number, ''), nullif(o.order_name, ''), '') , v_me.id, v_me.display_name, o.opened_by);
  return 'asked';
end $$;

-- the Order Clerk answers: OK closes it for Marketing (who can edit at once), or not now
create or replace function answer_edit_request(p_event bigint, p_ok boolean) returns void
language plpgsql security definer set search_path = public as $$
declare v_me profiles; e order_events; o orders;
begin
  v_me := me();
  select * into e from order_events where id = p_event and kind = 'edit_request' and for_user = v_me.id;
  if e.id is null then raise exception 'This request is not for you.'; end if;
  update order_events set read_at = coalesce(read_at, now()) where id = p_event;
  select * into o from orders where id = e.order_id;
  if p_ok then
    update orders set opened_by = null, opened_by_name = '', opened_at = null where id = e.order_id and opened_by = v_me.id;
  end if;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (e.order_id, case when p_ok then 'edit_allowed' else 'edit_refused' end,
          case when p_ok then v_me.display_name || ' closed the order - you can edit it now'
               else v_me.display_name || ' is still checking the order - try again a little later' end,
          v_me.id, v_me.display_name, e.actor);
end $$;

revoke all on function _pay_own_only() from public, anon;
revoke all on function _pay_is_mine(text, uuid) from public, anon;
revoke all on function _approval_on() from public, anon;
revoke all on function approvals_waiting() from public, anon;
revoke all on function decide_approval(uuid, boolean, text) from public, anon;
revoke all on function set_order_open(uuid, boolean) from public, anon;
revoke all on function request_order_edit(uuid) from public, anon;
revoke all on function answer_edit_request(bigint, boolean) from public, anon;
revoke all on function admin_delete_order(uuid) from public, anon;
grant execute on function _pay_own_only(), _pay_is_mine(text, uuid), _approval_on(), can_approve_orders(), is_vice_admin(),
  approvals_waiting(), decide_approval(uuid, boolean, text), set_order_open(uuid, boolean), request_order_edit(uuid),
  answer_edit_request(bigint, boolean), admin_delete_order(uuid), payment_orders(text, text, int), payment_history(text, int) to authenticated;
