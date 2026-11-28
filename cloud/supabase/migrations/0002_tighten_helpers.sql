-- PromoSys Demo 0.1 - security tidy-up (Supabase advisor):
--  * permission helpers are only callable by signed-in users (they are used by the row level security policies)
--  * fixed search_path on the two remaining functions
revoke all on function public.is_admin() from public, anon;
revoke all on function public.can_view_sheets() from public, anon;
revoke all on function public.can_view_progress() from public, anon;
revoke all on function public.is_clerk() from public, anon;
revoke all on function public.is_marketing() from public, anon;
revoke all on function public.has_stage(text) from public, anon;
grant execute on function public.is_admin() to authenticated;
grant execute on function public.can_view_sheets() to authenticated;
grant execute on function public.can_view_progress() to authenticated;
grant execute on function public.is_clerk() to authenticated;
grant execute on function public.is_marketing() to authenticated;
grant execute on function public.has_stage(text) to authenticated;
alter function public.pm_stage_keys() set search_path = public;
alter function public._order_header(public.orders, jsonb) set search_path = public;
