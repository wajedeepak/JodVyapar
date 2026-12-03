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
  /** A GSTIN is on the profile ("GST provided"; the number itself is never sent). */
  hasGstin: boolean;
  /** An admin approved the seller's business documents ("Documents verified"). */
  isDocumentsVerified: boolean;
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

/**
 * A product card as anyone sees it (landing page, Home sections, public browse): no match score. The seller is
 * anonymous.
 */
export interface PublicProductCard {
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
  createdAt: string;
}

/** A buyer search result: the public card plus the personal match. */
export interface ProductCard extends PublicProductCard {
  match: MatchInfo;
}

/** One page of scored products. An empty search (no text, no filters) has no items. */
export interface SearchResult {
  items: ProductCard[];
  page: number;
  pageSize: number;
  totalCount: number;
  /** Products left out because their unit can't be converted to the chosen price unit (0 without one). */
  hiddenByUnitCount: number;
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
  /** Optional unit the price range is per ("price per kg"). Empty: per each product's own unit. */
  priceUnitId: string;
  sort: SearchSort;
}

export const EMPTY_FILTERS: SearchFilters = {
  q: '',
  categoryId: '',
  stateId: '',
  cityId: '',
  priceMin: null,
  priceMax: null,
  priceUnitId: '',
  sort: 'best',
};
