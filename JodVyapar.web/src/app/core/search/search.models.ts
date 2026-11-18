import { PublicProduct, PublicRequirement } from '../listings/listing.models';

export const SEARCH_PAGE_SIZE = 12;
export const SEARCH_QUERY_MAX_LENGTH = 100;

export type MatchLabel = 'Best' | 'Good' | 'None';

/** "search" (typed text or filters), "yourListings" (matches for the user's own listings) or "listing" (one listing). */
export type ResultSource = 'search' | 'yourListings' | 'listing';

export type SearchSort = 'best' | 'newest';

/** Public summary of a listing's owner. Never has email, mobile or GSTIN number. */
export interface OwnerSummary {
  userId: string;
  fullName: string;
  companyName: string;
  cityName: string;
  stateName: string;
  isEmailVerified: boolean;
  isGstinVerified: boolean;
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

/** One of the user's own listings, by id and title. */
export interface ListingRef {
  id: string;
  title: string;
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
  seller: OwnerSummary;
  match: MatchInfo;
  /** For "matches for you": which of the user's requirements this product matched. */
  matchedFor: ListingRef | null;
  createdAt: string;
}

export interface RequirementCard {
  id: string;
  title: string;
  parentCategoryName: string;
  categoryName: string;
  budgetMin: number | null;
  budgetMax: number | null;
  quantity: number;
  unitSymbol: string;
  /** yyyy-MM-dd */
  neededBy: string | null;
  cityName: string;
  stateName: string;
  buyer: OwnerSummary;
  match: MatchInfo;
  /** For "matches for you": which of the user's products this requirement matched. */
  matchedFor: ListingRef | null;
  createdAt: string;
}

export interface SearchResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  source: ResultSource;
  /** False when source is yourListings and the user has no Active listings to match from. */
  hasOwnListings: boolean;
  /** For source "listing": the listing the matches are for. */
  for: ListingRef | null;
}

export interface TopMatches {
  as: 'Buyer' | 'Seller';
  hasOwnListings: boolean;
  products: ProductCard[];
  requirements: RequirementCard[];
}

export interface ProductDetail {
  product: PublicProduct;
  seller: OwnerSummary;
}

export interface RequirementDetail {
  requirement: PublicRequirement;
  buyer: OwnerSummary;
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
