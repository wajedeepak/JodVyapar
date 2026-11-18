import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Observable, Subject, catchError, map, of, switchMap } from 'rxjs';

import { errorMessage } from '../../core/forms/form-errors';
import { ProductCard, RequirementCard, SearchResult } from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { EmptyState, PageHeader, ResultsList, ResultsStatus } from '../../shared/ui';
import { ProductResultCard, RequirementResultCard } from './result-cards';

/** Route data: whose matches the page shows. */
export type ListingKind = 'product' | 'requirement';

const COPY = {
  product: {
    title: 'Matches for your product',
    back: { label: 'Back to my products', link: '/my/products' },
    emptyMessage: "When buyers post requirements that fit this product, they'll show up here.",
    notFound: "This product doesn't exist or isn't yours.",
  },
  requirement: {
    title: 'Matches for your requirement',
    back: { label: 'Back to my requirements', link: '/my/requirements' },
    emptyMessage: "When sellers list products that fit this requirement, they'll show up here.",
    notFound: "This requirement doesn't exist or isn't yours.",
  },
} as const;

type Outcome =
  | { page: number; result: SearchResult<ProductCard> | SearchResult<RequirementCard> }
  | { page: number; error: string; notFound: boolean };

/**
 * /my/products/:id/matches (requirements for one of my products) and /my/requirements/:id/matches
 * (products for one of my requirements). Same result cards and Load more as Search.
 */
@Component({
  selector: 'app-listing-matches-page',
  imports: [RouterLink, MatButtonModule, MatIcon, EmptyState, PageHeader, ResultsList, ProductResultCard, RequirementResultCard],
  template: `
    @if (notFound()) {
      <section class="card">
        <app-empty-state icon="search_off" title="Listing not found" [message]="copy().notFound" [headingLevel]="1">
          <div emptyStateActions>
            <a mat-flat-button [routerLink]="copy().back.link">{{ copy().back.label }}</a>
          </div>
        </app-empty-state>
      </section>
    } @else {
      <div class="page">
        <a class="back" [routerLink]="copy().back.link"><mat-icon aria-hidden="true">arrow_back</mat-icon>{{ copy().back.label }}</a>
        <app-page-header [title]="copy().title" [subtitle]="listingTitle()" />
        <p class="summary" role="status">
          @if (status() === 'ready' && count() > 0) {
            {{ totalCount() === 1 ? '1 match' : totalCount() + ' matches' }}, best first
          }
        </p>

        <app-results-list
          [status]="status()"
          [count]="count()"
          [totalCount]="totalCount()"
          [error]="loadError()"
          errorTitle="Couldn't load matches"
          loadingLabel="Loading matches…"
          [loadingMore]="loadingMore()"
          [loadMoreError]="loadMoreError()"
          [columns]="3"
          (retry)="start()"
          (loadMore)="loadMore()"
        >
          @if (kind() === 'requirement') {
            @for (product of products(); track product.id) {
              <li><app-product-result-card [product]="product" [headingLevel]="2" /></li>
            }
          } @else {
            @for (requirement of requirements(); track requirement.id) {
              <li><app-requirement-result-card [requirement]="requirement" [headingLevel]="2" /></li>
            }
          }
          <div resultsEmpty class="card">
            <app-empty-state icon="hourglass_empty" title="No matches yet" [message]="copy().emptyMessage" [compact]="true">
              <div emptyStateActions>
                <a mat-stroked-button routerLink="/search">Search instead</a>
              </div>
            </app-empty-state>
          </div>
        </app-results-list>
      </div>
    }
  `,
  styles: `
    .page {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
    }
    .back {
      display: inline-flex;
      align-items: center;
      align-self: flex-start;
      gap: var(--jv-space-1);
      font-size: var(--jv-font-size-sm);
      font-weight: var(--jv-font-weight-medium);

      mat-icon {
        width: var(--jv-icon-size-sm);
        height: var(--jv-icon-size-sm);
        font-size: var(--jv-icon-size-sm);
      }
    }
    .summary {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
    .card {
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ListingMatchesPage {
  private readonly search = inject(SearchService);

  /** Route parameter. */
  readonly id = input.required<string>();
  /** Route data. */
  readonly kind = input.required<ListingKind>();

  protected readonly copy = computed(() => COPY[this.kind()]);
  protected readonly status = signal<ResultsStatus>('loading');
  protected readonly notFound = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly loadingMore = signal(false);
  protected readonly loadMoreError = signal<string | null>(null);
  protected readonly products = signal<ProductCard[]>([]);
  protected readonly requirements = signal<RequirementCard[]>([]);
  protected readonly lastResult = signal<SearchResult<unknown> | null>(null);

  protected readonly count = computed(() => this.products().length + this.requirements().length);
  protected readonly totalCount = computed(() => this.lastResult()?.totalCount ?? 0);
  protected readonly listingTitle = computed(() => {
    const title = this.lastResult()?.for?.title;
    return title ? `“${title}”` : '';
  });

  private readonly pages = new Subject<number>();

  constructor() {
    this.pages
      .pipe(
        switchMap((page) =>
          this.fetch(page).pipe(
            map((result): Outcome => ({ page, result })),
            catchError((err: unknown) =>
              of<Outcome>({
                page,
                error: errorMessage(err),
                notFound: err instanceof HttpErrorResponse && (err.status === 404 || err.status === 400),
              }),
            ),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => this.show(outcome));

    toObservable(this.id)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.start());
  }

  protected start(): void {
    this.status.set('loading');
    this.notFound.set(false);
    this.loadError.set(null);
    this.loadMoreError.set(null);
    this.pages.next(1);
  }

  protected loadMore(): void {
    const last = this.lastResult();
    if (last && !this.loadingMore()) {
      this.loadingMore.set(true);
      this.loadMoreError.set(null);
      this.pages.next(last.page + 1);
    }
  }

  private fetch(page: number): Observable<SearchResult<ProductCard> | SearchResult<RequirementCard>> {
    return this.kind() === 'product' ? this.search.productMatches(this.id(), page) : this.search.requirementMatches(this.id(), page);
  }

  private show(outcome: Outcome): void {
    if ('error' in outcome) {
      if (outcome.page === 1) {
        this.notFound.set(outcome.notFound);
        this.loadError.set(outcome.error);
        this.status.set('error');
      } else {
        this.loadingMore.set(false);
        this.loadMoreError.set(outcome.error);
      }
      return;
    }

    const append = outcome.page > 1;
    if (this.kind() === 'requirement') {
      const items = outcome.result.items as ProductCard[];
      this.products.update((current) => (append ? [...current, ...items] : items));
    } else {
      const items = outcome.result.items as RequirementCard[];
      this.requirements.update((current) => (append ? [...current, ...items] : items));
    }
    this.lastResult.set(outcome.result);
    this.loadingMore.set(false);
    this.status.set('ready');
  }
}
