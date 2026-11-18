import { ParamMap, Params } from '@angular/router';

import { EMPTY_FILTERS, SEARCH_QUERY_MAX_LENGTH, SearchFilters, SearchSort } from './search.models';

function positiveNumber(value: string | null): number | null {
  if (value === null || value.trim() === '') {
    return null;
  }
  const n = Number(value);
  return Number.isFinite(n) && n > 0 ? n : null;
}

/** Reads the filters from the URL. Unknown or malformed values fall back to "not set", so a bad link still works. */
export function filtersFromParams(params: ParamMap): SearchFilters {
  const sort = params.get('sort');
  let priceMin = positiveNumber(params.get('priceMin'));
  let priceMax = positiveNumber(params.get('priceMax'));
  if (priceMin !== null && priceMax !== null && priceMin > priceMax) {
    [priceMin, priceMax] = [priceMax, priceMin];
  }
  const stateId = params.get('stateId') ?? '';

  return {
    q: (params.get('q') ?? '').slice(0, SEARCH_QUERY_MAX_LENGTH),
    categoryId: params.get('categoryId') ?? '',
    stateId,
    // A city only means something inside its state.
    cityId: stateId ? (params.get('cityId') ?? '') : '',
    priceMin,
    priceMax,
    sort: sort === 'newest' ? 'newest' : ('best' satisfies SearchSort),
  };
}

/** The filters as query params; empty values are null so Router removes them from the URL. */
export function filtersToParams(filters: SearchFilters): Params {
  return {
    q: filters.q.trim() || null,
    categoryId: filters.categoryId || null,
    stateId: filters.stateId || null,
    cityId: (filters.stateId && filters.cityId) || null,
    priceMin: filters.priceMin,
    priceMax: filters.priceMax,
    sort: filters.sort === 'best' ? null : filters.sort,
  };
}

/** How many filters (not the text, not the sort) are set: category, location, price. */
export function activeFilterCount(filters: SearchFilters): number {
  return [filters.categoryId, filters.stateId, filters.priceMin !== null || filters.priceMax !== null].filter(Boolean).length;
}

/** True when the user typed something or set a filter (otherwise the API returns "matches for you"). */
export function hasSearchInput(filters: SearchFilters): boolean {
  return filters.q.trim().length > 0 || activeFilterCount(filters) > 0;
}

export function sameFilters(a: SearchFilters, b: SearchFilters): boolean {
  return (Object.keys(EMPTY_FILTERS) as (keyof SearchFilters)[]).every((key) => a[key] === b[key]);
}
