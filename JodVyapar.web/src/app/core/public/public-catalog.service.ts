import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

import { environment } from '../../../environments/environment';
import { absoluteImages, absoluteMediaUrl } from '../listings/product.service';
import { searchParams } from '../search/search.service';
import { ProductDetail, PublicProductCard, SEARCH_PAGE_SIZE, SearchFilters } from '../search/search.models';
import { PopularCategory, PublicCategory, PublicSearchResult } from './public-catalog.models';

function withImageUrl<T extends { imageUrl: string | null }>(card: T): T {
  return card.imageUrl ? { ...card, imageUrl: absoluteMediaUrl(card.imageUrl) } : card;
}

/**
 * The public catalogue (/api/v1/public/...): open to visitors, and used with the token by the signed-in Home and
 * /browse (the API then leaves out the user's own products). Sellers are always anonymous; there are no scores.
 */
@Injectable({ providedIn: 'root' })
export class PublicCatalogService {
  private readonly http = inject(HttpClient);
  private readonly api = `${environment.apiBaseUrl}/public`;

  categories(): Observable<PublicCategory[]> {
    return this.http.get<PublicCategory[]>(`${this.api}/categories`);
  }

  popularCategories(): Observable<PopularCategory[]> {
    return this.http.get<PopularCategory[]>(`${this.api}/categories/popular`);
  }

  trending(): Observable<PublicProductCard[]> {
    return this.http.get<PublicProductCard[]>(`${this.api}/products/trending`).pipe(map((cards) => cards.map(withImageUrl)));
  }

  recent(): Observable<PublicProductCard[]> {
    return this.http.get<PublicProductCard[]>(`${this.api}/products/recent`).pipe(map((cards) => cards.map(withImageUrl)));
  }

  product(id: string): Observable<ProductDetail> {
    return this.http
      .get<ProductDetail>(`${this.api}/products/${encodeURIComponent(id)}`)
      .pipe(map((detail) => ({ ...detail, product: absoluteImages(detail.product) })));
  }

  /** Browse search; with no text and no filters it lists the newest products. Sort "best" is the API's relevance. */
  search(filters: SearchFilters, page: number, pageSize = SEARCH_PAGE_SIZE): Observable<PublicSearchResult> {
    return this.http
      .get<PublicSearchResult>(`${this.api}/search/products`, { params: searchParams(filters, page, pageSize) })
      .pipe(map((result) => ({ ...result, items: result.items.map(withImageUrl) })));
  }
}
