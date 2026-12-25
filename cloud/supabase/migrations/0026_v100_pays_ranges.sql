-- PromoSys 1.0 (2027) - PAYS Manual mode: size ranges and single sizes with their own unit price.
--   "range3:XS:XL"     every size from XS to XL (all sleeves)
--   "range4:XS:XL:s"   short sleeve only (also kids S/S, pre-schools, bottoms, other sizes) - ":l" long sleeve only
--   "range5:2XL:2XL"   one size; a typed size that is not in the list (e.g. "3B") matches only a single size of that name
-- The quantity is always counted from the size table, as for the size groups.

create or replace function public._size_order() returns text[] language sql immutable as $$
  select array['P4XS','P3XS','P2XS','PXS','PS','PM','PL','PXL',
               'K3XS','K2XS','KXS','KS','KM','KL','KXL','K2XL','K3XL',
               '4XS','3XS','2XS','XS','S','M','L','XL','2XL','3XL','4XL','5XL']
$$;

create or replace function public._size_in_range(p_label text, p_from text, p_to text) returns boolean language sql immutable as $$
  select case
    when array_position(_size_order(), upper(trim(p_label))) is null
      or array_position(_size_order(), upper(trim(p_from))) is null
      or array_position(_size_order(), upper(trim(p_to))) is null
      then upper(trim(p_label)) = upper(trim(p_from)) and upper(trim(p_from)) = upper(trim(p_to))
    else array_position(_size_order(), upper(trim(p_label)))
         between least(array_position(_size_order(), upper(trim(p_from))), array_position(_size_order(), upper(trim(p_to))))
             and greatest(array_position(_size_order(), upper(trim(p_from))), array_position(_size_order(), upper(trim(p_to))))
  end
$$;

create or replace function public._size_qty(p_sheet jsonb, p_key text) returns int language sql immutable as $$
  select case
    when p_sheet is null or jsonb_typeof(p_sheet) <> 'object' then 0
    when p_key = 'flags' then coalesce((select sum(_num(x->>'q'))
          from jsonb_array_elements(case when jsonb_typeof(p_sheet->'flagSizes') = 'array' then p_sheet->'flagSizes' else '[]'::jsonb end) x), 0)
    when p_key ~ '^range[0-9]{1,2}:' then coalesce((select sum(_num(x->>'q'))
          from jsonb_each(case when jsonb_typeof(p_sheet->'sizes') = 'object' then p_sheet->'sizes' else '{}'::jsonb end) g(k, v),
               jsonb_array_elements(case when jsonb_typeof(g.v) = 'array' then g.v else '[]'::jsonb end) x
         where coalesce((x->>'a')::boolean, false)
           and case split_part(p_key, ':', 4)
                 when '' then true
                 when 's' then g.k not in ('adultLong', 'kidsLong')
                 when 'l' then g.k in ('adultLong', 'kidsLong')
                 else false end
           and _size_in_range(coalesce(x->>'l', ''), split_part(p_key, ':', 2), split_part(p_key, ':', 3))), 0)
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

-- save_pricing keeps range keys (longer keys allowed: up to 32 characters)
do $$
declare d text;
begin
  d := pg_get_functiondef('public.save_pricing'::regproc);
  if position('range[0-9]' in d) = 0 then
    d := replace(d, $r$'key', left(l->>'key', 20)$r$, $r$'key', left(l->>'key', 32)$r$);
    d := replace(d, $r$or l->>'key' ~ '^(kids|kidsLong):(small|big)$';$r$,
                    $r$or l->>'key' ~ '^(kids|kidsLong):(small|big)$'
      or l->>'key' ~ '^range[0-9]{1,2}:[^:]{1,8}:[^:]{1,8}(:[sl])?$';$r$);
    if position('range[0-9]' in d) = 0 then raise exception 'save_pricing: could not add the range keys'; end if;
    execute d;
  end if;
end $$;
