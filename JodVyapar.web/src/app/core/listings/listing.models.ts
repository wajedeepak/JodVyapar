/** One page of a list from the API. */
export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export const LISTING_PAGE_SIZE = 12;

export const TITLE_MAX_LENGTH = 120;
export const DESCRIPTION_MAX_LENGTH = 2000;
export const MAX_KEYWORDS = 10;
export const KEYWORD_MAX_LENGTH = 40;

export const MAX_PRODUCT_IMAGES = 3;
/** Matches the API (ImageFileInspector.MaxMegabytes). */
export const MAX_IMAGE_MB = 5;
export const MAX_IMAGE_BYTES = MAX_IMAGE_MB * 1024 * 1024;

export type ProductStatus = 'Active' | 'Paused' | 'Removed';

export interface ProductImage {
  id: string;
  url: string;
  sortOrder: number;
}

/** The owner's view of a product. */
export interface Product {
  id: string;
  title: string;
  description: string | null;
  parentCategoryId: string;
  parentCategoryName: string;
  categoryId: string;
  categoryName: string;
  priceMin: number;
  priceMax: number | null;
  unitId: string;
  unitName: string;
  unitSymbol: string;
  minOrderQty: number;
  stateId: string;
  stateName: string;
  cityId: string;
  cityName: string;
  keywords: string[];
  status: ProductStatus;
  images: ProductImage[];
  createdAt: string;
  updatedAt: string;
}

/** Body of POST /products and PUT /products/{id}. */
export interface ProductRequest {
  title: string;
  description: string | null;
  categoryId: string | null;
  priceMin: number | null;
  priceMax: number | null;
  unitId: string;
  minOrderQty: number | null;
  stateId: string | null;
  cityId: string | null;
  keywords: string[];
}

/** A product as buyers see it (product page). Nothing identifies the seller. */
export interface PublicProduct {
  id: string;
  title: string;
  description: string | null;
  parentCategoryName: string;
  categoryName: string;
  priceMin: number;
  priceMax: number | null;
  unitSymbol: string;
  minOrderQty: number;
  stateName: string;
  cityName: string;
  keywords: string[];
  images: ProductImage[];
  createdAt: string;
}
