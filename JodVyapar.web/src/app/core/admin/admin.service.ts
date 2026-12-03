import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

import { environment } from '../../../environments/environment';
import { PagedResult } from '../listings/listing.models';
import { absoluteImages, absoluteMediaUrl } from '../listings/product.service';
import {
  AdminCategory,
  AdminDealDetail,
  AdminDealRow,
  AdminDealSummary,
  AdminProductDetail,
  AdminProductRow,
  AdminReportDetail,
  AdminReportRow,
  AdminUserDetail,
  AdminUserRow,
  AdminVerificationDetail,
  AdminVerificationRow,
  AuditLogEntry,
  DateRange,
  DealMetrics,
  Funnel,
  Overview,
  TimeSeries,
  TimeSeriesInterval,
  TimeSeriesMetric,
  TopLists,
} from './admin.models';

/** Query values; empty strings and null are left out, so filters map straight from the URL. */
export type QueryValues = Record<string, string | number | boolean | null | undefined>;

export function toParams(values: QueryValues): HttpParams {
  let params = new HttpParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== null && value !== undefined && value !== '') {
      params = params.set(key, String(value));
    }
  }
  return params;
}

function withImage<T extends { product: { imageUrl: string | null } }>(item: T): T {
  const url = item.product.imageUrl;
  return url ? { ...item, product: { ...item.product, imageUrl: absoluteMediaUrl(url) } } : item;
}

/** The admin API (/api/v1/admin/...). Every call needs the Admin role; the API checks it. */
@Injectable({ providedIn: 'root' })
export class AdminService {
  private readonly http = inject(HttpClient);
  private readonly api = `${environment.apiBaseUrl}/admin`;

  // ---- Metrics ----
  overview(range: DateRange): Observable<Overview> {
    return this.http.get<Overview>(`${this.api}/overview`, { params: toParams({ ...range }) });
  }

  funnel(range: DateRange): Observable<Funnel> {
    return this.http.get<Funnel>(`${this.api}/metrics/funnel`, { params: toParams({ ...range }) });
  }

  dealMetrics(range: DateRange): Observable<DealMetrics> {
    return this.http.get<DealMetrics>(`${this.api}/metrics/deals`, { params: toParams({ ...range }) });
  }

  top(range: DateRange): Observable<TopLists> {
    return this.http.get<TopLists>(`${this.api}/metrics/top`, { params: toParams({ ...range }) });
  }

  timeSeries(metric: TimeSeriesMetric, interval: TimeSeriesInterval, range: DateRange): Observable<TimeSeries> {
    return this.http.get<TimeSeries>(`${this.api}/metrics/timeseries`, { params: toParams({ metric, interval, ...range }) });
  }

  // ---- Users ----
  users(query: QueryValues): Observable<PagedResult<AdminUserRow>> {
    return this.http.get<PagedResult<AdminUserRow>>(`${this.api}/users`, { params: toParams(query) });
  }

  user(id: string): Observable<AdminUserDetail> {
    return this.http.get<AdminUserDetail>(`${this.api}/users/${encodeURIComponent(id)}`);
  }

  suspendUser(id: string, reason: string): Observable<AdminUserDetail> {
    return this.http.post<AdminUserDetail>(`${this.api}/users/${encodeURIComponent(id)}/suspend`, { reason });
  }

  reactivateUser(id: string): Observable<AdminUserDetail> {
    return this.http.post<AdminUserDetail>(`${this.api}/users/${encodeURIComponent(id)}/reactivate`, {});
  }

  // ---- Products ----
  products(query: QueryValues): Observable<PagedResult<AdminProductRow>> {
    return this.http
      .get<PagedResult<AdminProductRow>>(`${this.api}/products`, { params: toParams(query) })
      .pipe(map((page) => ({ ...page, items: page.items.map((p) => (p.imageUrl ? { ...p, imageUrl: absoluteMediaUrl(p.imageUrl) } : p)) })));
  }

  product(id: string): Observable<AdminProductDetail> {
    return this.http.get<AdminProductDetail>(`${this.api}/products/${encodeURIComponent(id)}`).pipe(map(absoluteImages));
  }

  hideProduct(id: string, reason: string): Observable<AdminProductDetail> {
    return this.http.post<AdminProductDetail>(`${this.api}/products/${encodeURIComponent(id)}/hide`, { reason }).pipe(map(absoluteImages));
  }

  restoreProduct(id: string): Observable<AdminProductDetail> {
    return this.http.post<AdminProductDetail>(`${this.api}/products/${encodeURIComponent(id)}/restore`, {}).pipe(map(absoluteImages));
  }

  // ---- Deals ----
  deals(query: QueryValues): Observable<PagedResult<AdminDealRow>> {
    return this.http
      .get<PagedResult<AdminDealRow>>(`${this.api}/deals`, { params: toParams(query) })
      .pipe(map((page) => ({ ...page, items: page.items.map(withImage) })));
  }

  deal(id: string): Observable<AdminDealDetail> {
    return this.http.get<AdminDealDetail>(`${this.api}/deals/${encodeURIComponent(id)}`).pipe(map(withImage));
  }

  dealSummary(id: string): Observable<AdminDealSummary> {
    return this.http.get<AdminDealSummary>(`${this.api}/deals/${encodeURIComponent(id)}/summary`).pipe(map(withImage));
  }

  /** The CSV as a file (the API applies the same filters, caps rows and logs the export). */
  exportDeals(query: QueryValues): Observable<Blob> {
    return this.http.get(`${this.api}/deals/export.csv`, { params: toParams(query), responseType: 'blob' });
  }

  // ---- Verifications ----
  verifications(query: QueryValues): Observable<PagedResult<AdminVerificationRow>> {
    return this.http.get<PagedResult<AdminVerificationRow>>(`${this.api}/verifications`, { params: toParams(query) });
  }

  verification(userId: string): Observable<AdminVerificationDetail> {
    return this.http.get<AdminVerificationDetail>(`${this.api}/verifications/${encodeURIComponent(userId)}`);
  }

  /** A private document file (Admin only; never a public URL). */
  verificationFile(userId: string, documentId: string): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.api}/verifications/${encodeURIComponent(userId)}/documents/${encodeURIComponent(documentId)}/file`, {
      observe: 'response',
      responseType: 'blob',
    });
  }

  approveVerification(userId: string): Observable<AdminVerificationDetail> {
    return this.http.post<AdminVerificationDetail>(`${this.api}/verifications/${encodeURIComponent(userId)}/approve`, {});
  }

  rejectVerification(userId: string, reason: string): Observable<AdminVerificationDetail> {
    return this.http.post<AdminVerificationDetail>(`${this.api}/verifications/${encodeURIComponent(userId)}/reject`, { reason });
  }

  // ---- Reports ----
  reports(query: QueryValues): Observable<PagedResult<AdminReportRow>> {
    return this.http.get<PagedResult<AdminReportRow>>(`${this.api}/reports`, { params: toParams(query) });
  }

  report(id: string): Observable<AdminReportDetail> {
    return this.http.get<AdminReportDetail>(`${this.api}/reports/${encodeURIComponent(id)}`);
  }

  resolveReport(id: string, outcome: 'Dismissed' | 'ActionTaken', note: string | null): Observable<AdminReportDetail> {
    return this.http.post<AdminReportDetail>(`${this.api}/reports/${encodeURIComponent(id)}/resolve`, { outcome, note });
  }

  // ---- Categories ----
  categories(): Observable<AdminCategory[]> {
    return this.http.get<AdminCategory[]>(`${this.api}/categories`);
  }

  createCategory(name: string, parentId: string | null): Observable<AdminCategory> {
    return this.http.post<AdminCategory>(`${this.api}/categories`, { name, parentId });
  }

  renameCategory(id: string, name: string): Observable<AdminCategory> {
    return this.http.put<AdminCategory>(`${this.api}/categories/${encodeURIComponent(id)}`, { name });
  }

  setCategoryActive(id: string, active: boolean): Observable<AdminCategory> {
    return this.http.post<AdminCategory>(`${this.api}/categories/${encodeURIComponent(id)}/${active ? 'activate' : 'deactivate'}`, {});
  }

  reorderCategories(parentId: string | null, orderedIds: string[]): Observable<AdminCategory[]> {
    return this.http.post<AdminCategory[]>(`${this.api}/categories/reorder`, { parentId, orderedIds });
  }

  // ---- Audit log ----
  auditLog(query: QueryValues): Observable<PagedResult<AuditLogEntry>> {
    return this.http.get<PagedResult<AuditLogEntry>>(`${this.api}/audit-log`, { params: toParams(query) });
  }
}
