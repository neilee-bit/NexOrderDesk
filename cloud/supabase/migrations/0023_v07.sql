-- PromoSys v0.7 - PAYS: size groups priced apart
--   "adultShort:xs" / "adultShort:main"  4XS-2XS ("Extra Small") apart from XS-5XL (also adultLong, bottom)
--   "kids:big" / "kids:small"            K2XL-K3XL apart from K3XS-KXL when the split button is on (also kidsLong)
-- The whole group keys keep working for every order saved before.

create or replace function public._size_qty(p_sheet jsonb, p_key text) returns int language sql immutable as $$
  select case
    when p_sheet is null or jsonb_typeof(p_sheet) <> 'object' then 0
    when p_key = 'flags' then coalesce((select sum(_num(x->>'q'))
          from jsonb_array_elements(case when jsonb_typeof(p_sheet->'flagSizes') = 'array' then p_sheet->'flagSizes' else '[]'::jsonb end) x), 0)
    else coalesce((select sum(_num(x->>'q'))
          from jsonb_array_elements(case when jsonb_typeof(p_sheet->'sizes'->split_part(p_key, ':', 1)) = 'array'
                                         then p_sheet->'sizes'->split_part(p_key, ':', 1) else '[]'::jsonb end) x
         where coalesce((x->>'a')::boolean, false)
           and case split_part(p_key, ':', 2)
                 when '' then true
                 when 'xs' then upper(trim(coalesce(x->>'l', ''))) in ('4XS', '3XS', '2XS')
                 when 'main' then upper(trim(coalesce(x->>'l', ''))) not in ('4XS', '3XS', '2XS')
                 when 'big' then upper(trim(coalesce(x->>'l', ''))) in ('K2XL', 'K3XL')
                 when 'small' then upper(trim(coalesce(x->>'l', ''))) not in ('K2XL', 'K3XL')
                 else false end), 0)
  end::int
$$;

do $$
declare d text;
begin
  d := pg_get_functiondef('public.save_pricing'::regproc);
  if position('(main|xs)' in d) = 0 then
    d := replace(d, $r$or l->>'key' ~ '^item[0-9]{1,2}$';$r$,
                    $r$or l->>'key' ~ '^item[0-9]{1,2}$'
      or l->>'key' ~ '^(adultShort|adultLong|bottom):(main|xs)$'
      or l->>'key' ~ '^(kids|kidsLong):(small|big)$';$r$);
    execute d;
  end if;
end $$;
