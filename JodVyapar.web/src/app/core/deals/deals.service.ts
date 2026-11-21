import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

import { environment } from '../../../environments/environment';
import { PagedResult } from '../listings/listing.models';
import { absoluteMediaUrl } from '../listings/product.service';
import {
  CounterRequest,
  DealAction,
  DealBucket,
  DealDetail,
  DealSummary,
  QuoteRequest,
  QuoteRequestResult,
  ReportReason,
  ReportTargetType,
} from './deal.models';

function withImage<T extends DealSummary>(deal: T): T {
  const url = deal.product.imageUrl;
  return url ? { ...deal, product: { ...deal.product, imageUrl: absoluteMediaUrl(url) } } : deal;
}

/** The ProblemDetails `code` of a failed request, if any. */
export function problemCode(error: unknown): string | null {
  return error instanceof HttpErrorResponse ? ((error.error as { code?: string } | null)?.code ?? null) : null;
}

/**
 * Deals (/api/v1/deals) and reports (/api/v1/reports). The API decides everything: membership (404 for
 * others), whose turn it is, the actions available and whether contact details are shown.
 */
@Injectable({ providedIn: 'root' })
export class DealsService {
  private readonly http = inject(HttpClient);
  private readonly api = `${environment.apiBaseUrl}/deals`;

  /** Buyer role. Returns the buyer's open deal for the product instead of a second one (`existing`). */
  requestQuote(request: QuoteRequest): Observable<QuoteRequestResult> {
    return this.http.post<QuoteRequestResult>(this.api, request).pipe(map((r) => ({ ...r, deal: withImage(r.deal) })));
  }

  list(bucket: DealBucket, page: number, pageSize: number): Observable<PagedResult<DealSummary>> {
    return this.http
      .get<PagedResult<DealSummary>>(this.api, { params: { bucket, page, pageSize } })
      .pipe(map((result) => ({ ...result, items: result.items.map(withImage) })));
  }

  get(id: string): Observable<DealDetail> {
    return this.http.get<DealDetail>(`${this.api}/${encodeURIComponent(id)}`).pipe(map(withImage));
  }

  attentionCount(): Observable<number> {
    return this.http.get<{ count: number }>(`${this.api}/attention-count`).pipe(map((r) => r.count));
  }

  counter(id: string, request: CounterRequest): Observable<DealDetail> {
    return this.http.post<DealDetail>(`${this.api}/${encodeURIComponent(id)}/counter`, request).pipe(map(withImage));
  }

  /** accept, decline or cancel. */
  act(id: string, action: Exclude<DealAction, 'counter'>): Observable<DealDetail> {
    return this.http.post<DealDetail>(`${this.api}/${encodeURIComponent(id)}/${action}`, {}).pipe(map(withImage));
  }

  report(targetType: ReportTargetType, targetId: string, reason: ReportReason, details: string | null): Observable<void> {
    return this.http.post<void>(`${environment.apiBaseUrl}/reports`, { targetType, targetId, reason, details });
  }
}
