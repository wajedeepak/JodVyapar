import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of } from 'rxjs';

import { environment } from '../../../environments/environment';
import { absoluteImages, absoluteMediaUrl } from '../listings/product.service';
import { ProductCard, ProductDetail, SEARCH_PAGE_SIZE, SearchFilters, SearchResult } from './search.models';

function withImageUrl(card: ProductCard): ProductCard {
  return card.imageUrl ? { ...card, imageUrl: absoluteMediaUrl(card.imageUrl) } : card;
}

/** Query params for the search endpoint. Empty filters are left out. */
export function searchParams(filters: SearchFilters, page: number, pageSize = SEARCH_PAGE_SIZE): HttpParams {
  let params = new HttpParams().set('page', page).set('pageSize', pageSize);
  if (filters.q.trim()) {
    params = params.set('q', filters.q.trim());
  }
  for (const key of ['categoryId', 'stateId', 'cityId', 'priceUnitId'] as const) {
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
 * Buyer product search and the product page opened from it (/api/v1/search/products,
 * /products/{id}/public). The API checks the held Buyer role for search; sellers stay anonymous.
 */
@Injectable({ providedIn: 'root' })
export class SearchService {
  private readonly http = inject(HttpClient);
  private readonly api = environment.apiBaseUrl;

  /** Buyer role. With no text and no filters the API returns no results. */
  searchProducts(filters: SearchFilters, page: number, pageSize = SEARCH_PAGE_SIZE): Observable<SearchResult> {
    return this.http
      .get<SearchResult>(`${this.api}/search/products`, { params: searchParams(filters, page, pageSize) })
      .pipe(map((result) => ({ ...result, items: result.items.map(withImageUrl) })));
  }

  getProduct(id: string): Observable<ProductDetail> {
    return this.http
      .get<ProductDetail>(`${this.api}/products/${encodeURIComponent(id)}/public`)
      .pipe(map((detail) => ({ ...detail, product: absoluteImages(detail.product) })));
  }

  /** Analytics only: fire and forget, never fails the caller. */
  matchOpened(productId: string, score: number): void {
    this.http
      .post<void>(`${this.api}/activity/match-opened`, { productId, score })
      .pipe(catchError(() => of(null)))
      .subscribe();
  }
}
