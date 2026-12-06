-- PromoSys v0.6.3
--  * new production section "In Embroidery" (embroidery is done outside): between Fabric Preparation & Cutting and
--    Sewing & Bundling, only for orders with an embroidery printing method
--  * the "T-Shirt / Jacket" workflow is called "GMT" (garment)
-- Additive and safe to run again.

-- 1) the section (after Sublimation Pressing, before Sewing & Bundling)
do $$
begin
  if not exists (select 1 from public.stages where key = 'in_embroidery') then
    update public.stages set seq = seq + 100 where seq >= 6;
    insert into public.stages (key, name, seq, skippable) values ('in_embroidery', 'In Embroidery', 6, false);
    update public.stages set seq = seq - 99 where seq >= 106;
  end if;
end $$;

-- 2) GMT
update public.workflows set name = 'GMT' where key = 'full' and name = 'T-Shirt / Jacket';

-- 3) the stages of an embroidery order: In Embroidery right before Sewing & Bundling
create or replace function public._with_embroidery(p_stages text[], p_methods text)
returns text[] language sql immutable set search_path = public as $$
  select case
    when p_stages is null or coalesce(p_methods, '') not ilike '%embroid%'
         or 'in_embroidery' = any (p_stages) or not ('sewing_bundling' = any (p_stages)) then p_stages
    else (select array_agg(x order by i, k)
            from (select s as x, i, 1 as k from unnest(p_stages) with ordinality t(s, i)
                  union all
                  select 'in_embroidery', array_position(p_stages, 'sewing_bundling'), 0) u)
  end $$;

-- 4) every approved order with embroidery gets the section (at approval, when the sheet changes later, and when an
--    order already in production gets embroidery) - unless Sewing & Bundling is already done
create or replace function public._orders_emb_stage() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.workflow_stages is not null and coalesce(new.print_methods, '') ilike '%embroid%'
     and not ('in_embroidery' = any (new.workflow_stages)) and 'sewing_bundling' = any (new.workflow_stages)
     and not exists (select 1 from stage_events e where e.order_id = new.id and e.stage_key in ('sewing_bundling', 'qc_packing', 'final_approval')) then
    new.workflow_stages := _with_embroidery(new.workflow_stages, new.print_methods);
  end if;
  return new;
end $$;
-- runs after orders_print_methods (triggers fire in name order), so print_methods is already up to date
drop trigger if exists orders_zz_emb_stage on public.orders;
create trigger orders_zz_emb_stage before insert or update on public.orders
  for each row execute function public._orders_emb_stage();

-- the current section follows when the stages of an order in production change
create or replace function public._orders_stages_changed() returns trigger
language plpgsql security definer set search_path = public as $$
begin
  if new.status = 'approved' and new.production_status in ('in_production', 'awaiting_final')
     and old.workflow_stages is distinct from new.workflow_stages then
    perform _recompute_progress(new.id);
  end if;
  return null;
end $$;
drop trigger if exists orders_stages_changed on public.orders;
create trigger orders_stages_changed after update of workflow_stages on public.orders
  for each row execute function public._orders_stages_changed();

-- 5) orders already in production with embroidery (not yet sewn)
update public.orders o set workflow_stages = public._with_embroidery(o.workflow_stages, o.print_methods)
 where o.status = 'approved' and o.production_status in ('in_production', 'awaiting_final')
   and coalesce(o.print_methods, '') ilike '%embroid%'
   and o.workflow_stages is not null and not ('in_embroidery' = any (o.workflow_stages))
   and 'sewing_bundling' = any (o.workflow_stages)
   and not exists (select 1 from public.stage_events e where e.order_id = o.id and e.stage_key in ('sewing_bundling', 'qc_packing', 'final_approval'));

-- 6) who marks it done: the people who do Fabric & Cutting or Sewing (the Admin can change it per person)
update public.profiles set stage_permissions = array_append(stage_permissions, 'in_embroidery')
 where not ('in_embroidery' = any (coalesce(stage_permissions, '{}')))
   and (stage_permissions && array['fabric_cutting', 'sewing_bundling']);

create or replace function public.pm_stage_keys() returns text[]
language sql immutable set search_path = public as
$$ select array['fabric_cutting', 'in_embroidery', 'sewing_bundling', 'qc_packing', 'final_approval'] $$;

revoke all on function public._with_embroidery(text[], text) from public, anon;
revoke all on function public._orders_emb_stage() from public, anon, authenticated;
revoke all on function public._orders_stages_changed() from public, anon, authenticated;

-- 7) orders without their own stage list never get In Embroidery (it is only for embroidery orders)
create or replace function public._order_stages(p_order uuid) returns text[]
language sql stable security definer set search_path = public as $$
  select coalesce(
    (select o.workflow_stages from orders o where o.id = p_order and o.workflow_stages is not null and cardinality(o.workflow_stages) > 0),
    (select array_agg(key order by seq) from stages where key <> 'in_embroidery'))
$$;
