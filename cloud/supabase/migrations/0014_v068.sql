-- PromoSys v0.6.8 - Finance can delete payments (also verified ones) and their slips.
-- Before: only the Admin could delete a verified payment; the person who added a payment could delete it while it waited.
-- The slip files of a deleted payment could only be removed by the Admin (others left them behind).

create or replace function delete_payment(p_id uuid)
returns jsonb language plpgsql security definer set search_path = public as $$
declare p payments; v_name text;
begin
  select * into p from payments where id = p_id for update;
  if p.id is null then raise exception 'Payment not found (it may have been deleted).'; end if;
  if not (is_admin() or can_finance() or (p.created_by = auth.uid() and p.status in ('pending', 'rejected'))) then
    raise exception 'Only Finance or the Admin can delete a payment Finance has verified.';
  end if;
  v_name := coalesce((select display_name from profiles where id = auth.uid()), '');
  delete from payments where id = p_id;
  insert into order_events (order_id, kind, message, actor, actor_name, for_user)
  values (p.order_id, 'payment_deleted',
          'Payment #' || p.payment_no || ' Rs ' || to_char(p.amount, 'FM999,999,999,990.00')
          || case when p.reference <> '' then ' (invoice ' || p.reference || ')' else '' end
          || case p.status when 'approved' then ', verified,' when 'rejected' then ', rejected,' else '' end
          || ' deleted by ' || v_name,
          auth.uid(), v_name, case when p.created_by is distinct from auth.uid() then p.created_by end);
  perform _pay_recompute(p.order_id);
  return jsonb_build_object('payment_no', p.payment_no, 'files', p.files);
end $$;
revoke all on function delete_payment(uuid) from public, anon;
grant execute on function delete_payment(uuid) to authenticated;

-- slips of payments: Finance may remove them, and everyone may remove the files they uploaded themselves
drop policy if exists storage_payment_slip_delete on storage.objects;
create policy storage_payment_slip_delete on storage.objects for delete
  using (bucket_id = 'attachments' and ((can_finance() and name like '%/payments/%') or owner_id = auth.uid()::text));
