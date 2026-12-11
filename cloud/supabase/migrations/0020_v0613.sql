-- PromoSys v0.6.13 - Build Brain (production intelligence)
--
-- bb_config      one row: the factory set-up the Admin edits in Build Brain → Settings (departments, people, machines,
--                working hours and days, efficiency, holidays, downtime, product standards, design buffers, heat
--                thresholds, rush rules). Empty = the app's starting values (marked "initial - confirm with real data").
-- bb_save_config the Admin saves it (whole JSON; the app keeps a version number so two Admins do not overwrite each other).
-- bb_orders()    the orders Build Brain plans: approved orders not completed, plus completed ones of the last
--                p_history_days days (their stage times are the history Build Brain learns from). Only the parts of the
--                sheet the workload depends on (sizes, flag sizes, jacket / bottom details, print methods) - not the
--                pictures. Runs with the caller's rights (row level security decides which orders they see).

create table if not exists bb_config (
  id int primary key default 1 check (id = 1),
  config jsonb not null default '{}'::jsonb,
  version int not null default 0,
  updated_at timestamptz not null default now(),
  updated_by_name text not null default ''
);
insert into bb_config (id) values (1) on conflict (id) do nothing;
alter table bb_config enable row level security;
drop policy if exists bb_config_read on bb_config;
create policy bb_config_read on bb_config for select to authenticated using (true);
revoke all on bb_config from anon;
grant select on bb_config to authenticated;

create or replace function bb_save_config(p_config jsonb, p_version int) returns bb_config
language plpgsql security definer set search_path = public as $$
declare v_me profiles; c bb_config;
begin
  v_me := me();
  if v_me.id is null or not coalesce(v_me.is_admin, false) then raise exception 'Only the Admin can change the Build Brain settings.'; end if;
  if jsonb_typeof(p_config) <> 'object' then raise exception 'The settings are not valid.'; end if;
  if octet_length(p_config::text) > 200000 then raise exception 'The settings are too large.'; end if;
  update bb_config set config = p_config, version = version + 1, updated_at = now(), updated_by_name = v_me.display_name
   where id = 1 and version = p_version returning * into c;
  if c.id is null then raise exception 'Someone else saved the Build Brain settings meanwhile. Close the settings, open them again and repeat your change.'; end if;
  return c;
end $$;

create or replace function bb_orders(p_history_days int default 120)
returns table (
  id uuid, order_number text, order_name text, customer text, delivery_date date, layout text, order_type_id text, order_type_name text,
  production_status text, current_stage text, workflow_stages jsonb, print_methods text, finance_hold boolean,
  approved_at timestamptz, completed_at timestamptz, preview text, designer text, terms text, sheet jsonb, stage_done jsonb, updated_at timestamptz)
language sql stable security invoker set search_path = public as $$
  select o.id, o.order_number, o.order_name, o.customer, o.delivery_date, o.layout, o.order_type_id::text, o.order_type_name,
         o.production_status, o.current_stage, to_jsonb(o.workflow_stages), o.print_methods, coalesce(o.finance_hold, false),
         o.approved_at, o.completed_at, o.preview, o.designer, coalesce(f.terms, ''),
         case when o.sheet is null then null else jsonb_strip_nulls(jsonb_build_object(
           'sizes', o.sheet->'sizes', 'flagSizes', o.sheet->'flagSizes', 'flagUnit', o.sheet->'flagUnit',
           'jacketType', o.sheet->'jacketType', 'jacketCollar', o.sheet->'jacketCollar', 'jacketSleeve', o.sheet->'jacketSleeve',
           'jacketClosure', o.sheet->'jacketClosure', 'jacketPockets', o.sheet->'jacketPockets', 'jacketExtras', o.sheet->'jacketExtras',
           'bottomType', o.sheet->'bottomType', 'waist', o.sheet->'waist', 'pockets', o.sheet->'pockets', 'extras', o.sheet->'extras',
           'sleeve', o.sheet->'sleeve', 'sleeveLength', o.sheet->'sleeveLength', 'hasPiping', o.sheet->'hasPiping', 'hasPlacket', o.sheet->'hasPlacket',
           'printMethods', o.sheet->'printMethods', 'col1Sleeve', o.sheet->'col1Sleeve', 'col2Sleeve', o.sheet->'col2Sleeve')) end,
         (select jsonb_object_agg(e.stage_key, e.done_at) from stage_events e where e.order_id = o.id),
         o.updated_at
    from orders o
    left join order_finance f on f.order_id = o.id
   where o.status = 'approved'
     and (o.production_status <> 'completed' or o.completed_at > now() - make_interval(days => greatest(0, least(coalesce(p_history_days, 120), 400))))
$$;

revoke all on function bb_save_config(jsonb, int), bb_orders(int) from public, anon;
grant execute on function bb_save_config(jsonb, int), bb_orders(int) to authenticated;
