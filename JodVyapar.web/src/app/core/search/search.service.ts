import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of } from 'rxjs';

import { environment } from '../../../environments/environment';
import { absoluteImages, absoluteMediaUrl } from '../listings/product.service';
import {
  ProductCard,
  ProductDetail,
  RequirementCard,
  RequirementDetail,
  SEARCH_PAGE_SIZE,
  SearchFilters,
  SearchResult,
  TopMatches,
} from './search.models';

function withImageUrls(page: SearchResult<ProductCard>): SearchResult<ProductCard> {
  return { ...page, items: page.items.map(withImageUrl) };
}

function withImageUrl(card: ProductCard): ProductCard {
  return card.imageUrl ? { ...card, imageUrl: absoluteMediaUrl(card.imageUrl) } : card;
}

/** Query params for the search endpoints. Empty filters are left out. */
export function searchParams(filters: SearchFilters, page: number, pageSize = SEARCH_PAGE_SIZE): HttpParams {
  let params = new HttpParams().set('page', page).set('pageSize', pageSize);
  if (filters.q.trim()) {
    params = params.set('q', filters.q.trim());
  }
  for (const key of ['categoryId', 'stateId', 'cityId'] as const) {
    if (filters[key]) {
      params = params.set(key, filters[key]);
    }
  }
  if (filters.priceMin !== null) {
    params = params.set('priceMin', filters.priceMin);
  }
  if (filters.priceMax !== null) {
    params = params.set('priceMax', filters.priceMax);
  }
  if (filters.sort !== 'best') {
    params = params.set('sort', filters.sort);
  }
  return params;
}

/**
 * Search, matches and the public listing pages (/api/v1/search, /matches, /products|requirements/{id}/...).
 * The API checks held roles: only Buyers search products, only Sellers search requirements.
 */
@Injectable({ providedIn: 'root' })
export class SearchService {
  private readonly http = inject(HttpClient);
  private readonly api = environment.apiBaseUrl;

  /** Buyer role. With no text and no filters the API returns matches for the user's own requirements. */
  searchProducts(filters: SearchFilters, page: number, pageSize = SEARCH_PAGE_SIZE): Observable<SearchResult<ProductCard>> {
    return this.http
      .get<SearchResult<ProductCard>>(`${this.api}/search/products`, { params: searchParams(filters, page, pageSize) })
      .pipe(map(withImageUrls));
  }

  /** Seller role. With no text and no filters the API returns matches for the user's own products. */
  searchRequirements(filters: SearchFilters, page: number, pageSize = SEARCH_PAGE_SIZE): Observable<SearchResult<RequirementCard>> {
    return this.http.get<SearchResult<RequirementCard>>(`${this.api}/search/requirements`, {
      params: searchParams(filters, page, pageSize),
    });
  }

  /** Requirements matching one of the seller's own products. */
  productMatches(productId: string, page: number, pageSize = SEARCH_PAGE_SIZE): Observable<SearchResult<RequirementCard>> {
    return this.http.get<SearchResult<RequirementCard>>(`${this.api}/products/${encodeURIComponent(productId)}/matches`, {
      params: { page, pageSize },
    });
  }

  /** Products matching one of the buyer's own requirements. */
  requirementMatches(requirementId: string, page: number, pageSize = SEARCH_PAGE_SIZE): Observable<SearchResult<ProductCard>> {
    return this.http
      .get<SearchResult<ProductCard>>(`${this.api}/requirements/${encodeURIComponent(requirementId)}/matches`, {
        params: { page, pageSize },
      })
      .pipe(map(withImageUrls));
  }

  /** Up to 5 best matches across the user's own listings for the side the UI shows (a held role). */
  topMatches(as: 'Buyer' | 'Seller'): Observable<TopMatches> {
    return this.http
      .get<TopMatches>(`${this.api}/matches/top`, { params: { as } })
      .pipe(map((top) => ({ ...top, products: top.products.map(withImageUrl) })));
  }

  getProduct(id: string): Observable<ProductDetail> {
    return this.http
      .get<ProductDetail>(`${this.api}/products/${encodeURIComponent(id)}/public`)
      .pipe(map((detail) => ({ ...detail, product: absoluteImages(detail.product) })));
  }

  getRequirement(id: string): Observable<RequirementDetail> {
    return this.http.get<RequirementDetail>(`${this.api}/requirements/${encodeURIComponent(id)}/public`);
  }

  /** Analytics only: fire and forget, never fails the caller. */
  matchOpened(targetType: 'Product' | 'Requirement', targetId: string, score: number): void {
    this.http
      .post<void>(`${this.api}/activity/match-opened`, { targetType, targetId, score })
      .pipe(catchError(() => of(null)))
      .subscribe();
  }
}
