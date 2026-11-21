import { PublicProduct } from '../listings/listing.models';

export const SEARCH_PAGE_SIZE = 12;
export const SEARCH_QUERY_MAX_LENGTH = 100;

export type MatchLabel = 'Best' | 'Good' | 'None';

export type SearchSort = 'best' | 'newest';

/**
 * How buyers see the seller of a product until a deal is finalized: location, verification and
 * member-since only. Never a user id, name, company, email, mobile or GSTIN number.
 */
export interface SellerSummary {
  cityName: string;
  stateName: string;
  isEmailVerified: boolean;
  isGstinVerified: boolean;
  memberSince: string;
}

export interface MatchReason {
  text: string;
  isPositive: boolean;
}

export interface MatchInfo {
  /** 0 to 100. */
  score: number;
  label: MatchLabel;
  /** Up to 4, positive ones first. */
  reasons: MatchReason[];
}

export interface ProductCard {
  id: string;
  title: string;
  parentCategoryName: string;
  categoryName: string;
  priceMin: number;
  priceMax: number | null;
  unitSymbol: string;
  minOrderQty: number;
  cityName: string;
  stateName: string;
  imageUrl: string | null;
  seller: SellerSummary;
  match: MatchInfo;
  createdAt: string;
}

/** One page of scored products. An empty search (no text, no filters) has no items. */
export interface SearchResult {
  items: ProductCard[];
  page: number;
  pageSize: number;
  totalCount: number;
}

/** GET /products/{id}/public. `isOwn` is true on the viewer's own product (no "Request quote"). */
export interface ProductDetail {
  product: PublicProduct;
  seller: SellerSummary;
  isOwn: boolean;
}

/** The search inputs, as kept in the URL query string. Empty values are left out. */
export interface SearchFilters {
  q: string;
  /** A category or a subcategory. */
  categoryId: string;
  stateId: string;
  cityId: string;
  priceMin: number | null;
  priceMax: number | null;
  sort: SearchSort;
}

export const EMPTY_FILTERS: SearchFilters = {
  q: '',
  categoryId: '',
  stateId: '',
  cityId: '',
  priceMin: null,
  priceMax: null,
  sort: 'best',
};
