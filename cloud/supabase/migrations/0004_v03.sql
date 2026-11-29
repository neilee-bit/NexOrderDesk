-- =====================================================================================================
-- PromoSys v0.3 - additive upgrade (existing users, orders, progress and documents are kept)
--  * Finance Checking: Marketing orders are checked (price, advance, payment documents) before the Order Clerk
--  * Admin can delete complete orders (test orders); files are removed by the app
--  * printing-method workflows: the app sends the stages of the order (validated here)
--  * profile pictures (tiny JPEG kept in the profile, no file storage)
--  * Admin usage report (keep the free plan below 500 MB) and archiving of old order sheets to the company server
-- =====================================================================================================

-- ------------------------------------------------------------------ users
alter table public.profiles add column if not exists can_finance_check boolean not null default false;
alter table public.profiles add column if not exists avatar text not null default '';
do $$ begin
  alter table public.profiles add constraint profiles_avatar_size check (length(avatar) <= 60000);
exception when duplicate_object then null; end $$;
insert into public.departments (key, name, sort) values ('finance', 'Finance Checking', 15) on conflict (key) do nothing;

create or replace function public.can_finance() returns boolean
language sql stable security definer set search_path = public as $$
  select coalesce((select is_admin or can_finance_check from profiles where id = auth.uid() and active), false)
$$;
revoke all on function public.can_finance() from public, anon;
grant execute on function public.can_finance() to authenticated;

-- Finance checking is required as soon as one active (non-Admin) account has the Finance Checking permission
create or replace function public.finance_required() returns boolean
language sql stable security definer set search_path = public as $$
  select exists (select 1 from profiles where can_finance_check and active and not is_admin)
$$;
revoke all on function public.finance_required() from public, anon;
grant execute on function public.finance_required() to authenticated;

-- every user can set their own profile picture (small JPEG as base64, made by the app)
create or replace function public.set_my_avatar(p_avatar text) returns void
language plpgsql security definer set search_path = public as $$
begin
  if auth.uid() is null then raise exception 'Not signed in.'; end if;
  if length(coalesce(p_avatar, '')) > 60000 then raise exception 'The picture is too big.'; end if;
  update profiles set avatar = coalesce(p_avatar, '') where id = auth.uid();
end $$;
revoke all on function public.set_my_avatar(text) from public, anon;
grant execute on function public.set_my_avatar(text) to authenticated;

-- ------------------------------------------------------------------ orders: finance check
alter table public.orders add column if not exists finance_status  text not null default 'not_required';
alter table public.orders add column if not exists finance_by      uuid references public.profiles (id) on delete set null;
alter table public.orders add column if not exists finance_by_name text not null default '';
alter table public.orders add column if not exists finance_at      timestamptz;
alter table public.orders add column if not exists finance_note    text not null default '';
do $$ begin
  alter table public.orders add constraint orders_finance_status check (finance_status in ('not_required', 'pending', 'approved', 'rejected'));
exception when duplicate_object then null; end $$;
create index if not exists orders_finance_queue on public.orders (finance_status, activity_at) where status = 'submitted';

-- Finance reads the Marketing orders sent in (and their price / advance sheet / payment documents)
drop policy if exists orders_read on public.orders;
create policy orders_read on public.orders for select to authenticated using (
  public.is_admin()
  or (public.is_clerk() and status <> 'draft')
  or (created_by = auth.uid() and public.can_view_sheets())
  or (public.can_view_progress() and status = 'approved')
  or (public.can_view_declined() and declined_at is not null)
  or (public.can_view_history() and status <> 'draft')
  or (public.can_finance() and status <> 'draft' and origin = 'marketing')
);
drop policy if exists finance_read on public.order_finance;
create policy finance_read on public.order_finance for select to authenticated using (
  public.is_admin() or public.is_clerk() or public.can_finance()
  or exists (select 1 from public.orders o where o.id = order_id and o.created_by = auth.uid())
);
drop policy if exists storage_read on storage.objects;
create policy storage_read on storage.objects for select to authenticated using (
  (bucket_id = 'sheet-assets' and (public.can_view_sheets() or public.can_finance()))
  or (bucket_id = 'documents' and (public.can_view_sheets() or public.can_view_progress()))
  or (bucket_id = 'attachments' and (public.is_admin() or public.is_clerk() or public.is_marketing() or public.can_finance()))
);
-- Admin removes online files (deleted orders, files moved to the company server)
drop policy if exists storage_admin_delete on storage.objects;
create policy storage_admin_delete on storage.objects for delete to authenticated using (
  bucket_id in ('sheet-assets', 'documents', 'attachments') and public.is_admin()
);

-- Finance: approve (FIN. OK -> the order goes to the Order Clerk) or reject (back to Marketing with the reason)
create or replace function public.finance_review(p_id uuid, p_ok boolean, p_note text, p_expected text default null)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders;
begin
  v_me := me();
  if v_me.id is null or not can_finance() then raise exception 'Only Finance Checking can check payments.'; end if;
  select * into o from orders where id = p_id for update;
  if o.id is null then raise exception 'Order not found.'; end if;
  if o.status <> 'submitted' then raise exception 'This order is not waiting for a check any more (it is %).', o.status; end if;
  if o.finance_status = 'approved' then raise exception 'This order was already approved by Finance.'; end if;
  if p_expected is not null and p_expected <> '' and o.updated_at > p_expected::timestamptz + interval '1 millisecond' then
    raise exception 'Marketing changed this order while you were checking it. Open it again.';
  end if;
  if not p_ok and coalesce(trim(p_note), '') = '' then raise exception 'Write the reason, so Marketing can correct the price / advance.'; end if;

  if p_ok then
    update orders set finance_status = 'approved', finance_by = v_me.id, finance_by_name = v_me.display_name, finance_at = now(),
                      finance_note = left(coalesce(trim(p_note), ''), 2000), activity_at = now(), updated_at = now()
     where id = p_id;
    insert into order_events (order_id, kind, message, actor, actor_name)
    values (p_id, 'finance_ok', 'Payment checked - FIN. OK by ' || v_me.display_name, v_me.id, v_me.display_name);
  else
    update orders set finance_status = 'rejected', finance_by = v_me.id, finance_by_name = v_me.display_name, finance_at = now(),
                      finance_note = left(trim(p_note), 2000),
                      status = 'declined', declined_at = now(), decline_reason = left('Finance: ' || trim(p_note), 2000), updated_at = now()
     where id = p_id;
    insert into order_events (order_id, kind, message, actor, actor_name, for_user)
    values (p_id, 'declined', left('Finance: ' || trim(p_note), 2000), v_me.id, v_me.display_name, o.created_by);
  end if;
  select * into o from orders where id = p_id;
  return o;
end $$;
revoke all on function public.finance_review(uuid, boolean, text, text) from public, anon;
grant execute on function public.finance_review(uuid, boolean, text, text) to authenticated;

-- every (re)submission from Marketing waits for Finance again when Finance checking is in use
create or replace function public._finance_on_submit() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.status = 'submitted' and (tg_op = 'INSERT' or old.status is distinct from 'submitted' or new.submit_count <> old.submit_count) then
    if new.origin = 'marketing' and finance_required() then
      new.finance_status := 'pending'; new.finance_at := null; new.finance_by := null; new.finance_by_name := ''; new.finance_note := '';
    else
      new.finance_status := 'not_required';
    end if;
  end if;
  return new;
end $$;
revoke all on function public._finance_on_submit() from public, anon, authenticated;
drop trigger if exists orders_finance_on_submit on public.orders;
create trigger orders_finance_on_submit before insert or update on public.orders
  for each row execute function public._finance_on_submit();

-- ------------------------------------------------------------------ approve: Finance first; stages from the printing method
create or replace function public.approve_order(p_id uuid, p_order jsonb, p_sheet jsonb, p_pdf_path text, p_file_name text)
returns public.orders
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_ver int; v_wf workflows; v_expected text; v_stages text[];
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
    if o.finance_status = 'pending' then raise exception 'Finance has not checked the price and advance of this order yet.'; end if;
    v_expected := p_order->>'expected_updated_at';
    if v_expected is not null and v_expected <> '' and o.updated_at > v_expected::timestamptz + interval '1 millisecond' then
      raise exception 'Marketing changed this order while you were checking it. Close it and open it again from Incoming orders.';
    end if;
  end if;

  o := _order_header(o, p_order - 'expected_updated_at' - 'workflow_key' - 'workflow_stages');
  if coalesce(o.order_number, '') = '' then raise exception 'Enter the order number before approving.'; end if;
  if exists (select 1 from orders x where x.id <> o.id and x.status = 'approved' and lower(x.order_number) = lower(o.order_number)) then
    raise exception 'Order number % is already used by another approved order.', o.order_number;
  end if;

  select * into v_wf from workflows where key = nullif(p_order->>'workflow_key', '') and active;
  if v_wf.key is null then select * into v_wf from workflows where o.order_type_id = any (order_types) and active order by sort limit 1; end if;
  if v_wf.key is null then select * into v_wf from workflows where key = 'full'; end if;
  v_stages := v_wf.stages;

  -- the stages the app worked out from the printing method (only known stages; Received first, Final Approval last)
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
    workflow_key = v_wf.key, workflow_stages = v_stages, updated_at = now()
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
  values (o.id, 'approved', 'Order #' || o.order_number || ' approved by ' || v_me.display_name || ' (' || v_wf.name || ')',
          v_me.id, v_me.display_name, case when o.created_by <> v_me.id then o.created_by end);

  select * into o from orders where id = o.id;
  return o;
end $$;

-- DTF transfer orders: Received -> Design -> Final Approval
insert into public.workflows (key, name, stages, order_types, complete_with_stage, sort) values
  ('dtf', 'DTF', array['order_received','design','final_approval'], array['dtf'], null, 40)
on conflict (key) do nothing;
update public.stages set name = 'Final Approval' where key = 'final_approval' and name = 'Final Approval by Production Manager';

-- ------------------------------------------------------------------ Admin: delete a complete order
-- Returns the files of the order (online paths and company server "lan:" references) so the app can remove them.
create or replace function public.admin_delete_order(p_id uuid) returns jsonb
language plpgsql security definer set search_path = public as $$
declare v_me profiles; o orders; v_files jsonb;
begin
  v_me := me();
  if v_me.id is null or not v_me.is_admin or not v_me.active then raise exception 'Only the Admin can delete orders.'; end if;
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
  ) q;
  delete from orders where id = p_id;          -- finance, progress, history and document rows go with it (cascade)
  return jsonb_build_object('order_number', o.order_number, 'order_name', o.order_name, 'files', v_files);
end $$;
revoke all on function public.admin_delete_order(uuid) from public, anon;
grant execute on function public.admin_delete_order(uuid) to authenticated;

-- ------------------------------------------------------------------ Admin: keep the free plan small
-- usage report: database size, file storage per bucket, rows
create or replace function public.admin_usage() returns jsonb
language plpgsql security definer set search_path = public, storage as $$
declare v jsonb;
begin
  if not is_admin() then raise exception 'Only the Admin can see the usage.'; end if;
  select jsonb_build_object(
    'database_bytes', pg_database_size(current_database()),
    'orders', (select count(*) from public.orders),
    'orders_with_sheet', (select count(*) from public.orders where not (sheet ? 'archived')),
    'sheets_bytes', (select coalesce(sum(pg_column_size(sheet)), 0) from public.orders),
    'events', (select count(*) from public.order_events),
    'storage', (select coalesce(jsonb_object_agg(bucket_id, jsonb_build_object('files', n, 'bytes', b)), '{}'::jsonb) from (
                  select bucket_id, count(*) n, coalesce(sum((metadata->>'size')::bigint), 0) b
                    from storage.objects group by bucket_id) s)
  ) into v;
  return v;
end $$;
revoke all on function public.admin_usage() from public, anon;
grant execute on function public.admin_usage() to authenticated;

-- an old order's full sheet is kept on the company server: the online row keeps only the light details
create or replace function public.admin_archive_sheet(p_id uuid, p_ref text) returns void
language plpgsql security definer set search_path = public as $$
begin
  if not is_admin() then raise exception 'Only the Admin can archive orders.'; end if;
  update orders set sheet = jsonb_build_object('archived', true, 'ref', coalesce(p_ref, ''), 'at', now())
   where id = p_id and status = 'approved' and not (sheet ? 'archived');
end $$;
revoke all on function public.admin_archive_sheet(uuid, text) from public, anon;
grant execute on function public.admin_archive_sheet(uuid, text) to authenticated;

-- a file moved from online storage to the company server: every reference to it is updated
create or replace function public.admin_relocate_file(p_bucket text, p_old text, p_new text) returns int
language plpgsql security definer set search_path = public as $$
declare n int := 0; c int;
begin
  if not is_admin() then raise exception 'Only the Admin can move files.'; end if;
  if p_bucket = 'documents' then
    update documents set storage_path = p_new where storage_path = p_old; get diagnostics c = row_count; n := n + c;
    update orders set pdf_path = p_new where pdf_path = p_old; get diagnostics c = row_count; n := n + c;
  elsif p_bucket = 'attachments' then
    update order_finance set advance = jsonb_set(advance, '{files}', (
        select jsonb_agg(case when f->>'path' = p_old then jsonb_set(f, '{path}', to_jsonb(p_new)) else f end)
          from jsonb_array_elements(advance->'files') f))
     where jsonb_typeof(advance->'files') = 'array' and advance->'files' @> jsonb_build_array(jsonb_build_object('path', p_old));
    get diagnostics c = row_count; n := n + c;
  end if;
  return n;
end $$;
revoke all on function public.admin_relocate_file(text, text, text) from public, anon;
grant execute on function public.admin_relocate_file(text, text, text) to authenticated;
