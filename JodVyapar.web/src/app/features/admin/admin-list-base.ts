import { Directive, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, Subject, catchError, map, merge, of, switchMap, tap } from 'rxjs';

import { QueryValues } from '../../core/admin/admin.service';
import { errorMessage } from '../../core/forms/form-errors';
import { PagedResult } from '../../core/listings/listing.models';
import { DataTableStatus } from '../../shared/ui';

export const ADMIN_PAGE_SIZE = 20;

type Outcome<T> = { result: PagedResult<T> } | { error: string };

/**
 * A paged admin list whose filters live in the URL (?q=&status=&page=), so a filtered view can be refreshed,
 * shared and reached with Back. Subclasses name their filter keys and fetch a page.
 */
@Directive()
export abstract class AdminListBase<T> {
  protected readonly route = inject(ActivatedRoute);
  protected readonly router = inject(Router);

  /** Query-string keys used as filters (besides page). */
  protected abstract readonly filterKeys: readonly string[];
  protected abstract fetch(values: QueryValues): Observable<PagedResult<T>>;

  private readonly query = toSignal(this.route.queryParamMap, { requireSync: true });

  protected readonly status = signal<DataTableStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly result = signal<PagedResult<T> | null>(null);
  protected readonly rows = computed(() => this.result()?.items ?? []);
  protected readonly page = computed(() => Math.max(1, Number(this.query().get('page')) || 1));
  protected readonly totalCount = computed(() => this.result()?.totalCount ?? 0);
  protected readonly pageSize = ADMIN_PAGE_SIZE;

  private readonly retry = new Subject<void>();

  constructor() {
    merge(toObservable(this.query), this.retry)
      .pipe(
        map(() => this.values()),
        tap(() => {
          this.status.set('loading');
          this.loadError.set(null);
        }),
        switchMap((values) =>
          this.fetch(values).pipe(
            map((result): Outcome<T> => ({ result })),
            catchError((err: unknown) => of<Outcome<T>>({ error: errorMessage(err) })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => {
        if ('error' in outcome) {
          this.loadError.set(outcome.error);
          this.status.set('error');
        } else {
          this.result.set(outcome.result);
          this.status.set('ready');
        }
      });
  }

  /** The current value of a filter ("" when not set). */
  protected filter(key: string): string {
    return this.query().get(key) ?? '';
  }

  /** Changes filters (empty values are removed from the URL) and goes back to page 1. */
  protected setFilters(patch: Record<string, string | null>): void {
    const queryParams: Record<string, string | null> = { page: null };
    for (const [key, value] of Object.entries(patch)) {
      queryParams[key] = value?.trim() ? value.trim() : null;
    }
    this.router.navigate([], { relativeTo: this.route, queryParams, queryParamsHandling: 'merge' });
  }

  protected clearFilters(): void {
    this.setFilters(Object.fromEntries(this.filterKeys.map((key) => [key, null])));
  }

  protected setPage(page: number): void {
    this.router.navigate([], { relativeTo: this.route, queryParams: { page: page > 1 ? page : null }, queryParamsHandling: 'merge' });
  }

  protected reload(): void {
    this.retry.next();
  }

  protected readonly hasFilters = computed(() => this.filterKeys.some((key) => !!this.query().get(key)));

  private values(): QueryValues {
    const values: QueryValues = { page: this.page(), pageSize: this.pageSize };
    for (const key of this.filterKeys) {
      values[key] = this.query().get(key);
    }
    return values;
  }
}
