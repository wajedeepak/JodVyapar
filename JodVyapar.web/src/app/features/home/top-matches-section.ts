import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Subject, catchError, map, merge, of, switchMap, tap } from 'rxjs';

import { ActiveMode } from '../../core/auth/auth.models';
import { errorMessage } from '../../core/forms/form-errors';
import { TopMatches } from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { EmptyState, ResultsList, ResultsStatus } from '../../shared/ui';
import { ProductResultCard, RequirementResultCard } from '../search/result-cards';

const COPY = {
  Buyer: {
    subtitle: 'Products that fit your active requirements.',
    noListings: { title: 'Post a requirement to get matches', link: '/requirements/new', label: 'Post a requirement' },
    none: "No products match your requirements yet. We'll show them here as sellers list them.",
  },
  Seller: {
    subtitle: 'Buyer requirements that fit your active products.',
    noListings: { title: 'Add a product to get matches', link: '/products/new', label: 'Add a product' },
    none: "No buyer requirements match your products yet. We'll show them here as buyers post them.",
  },
} as const;

type Outcome = { top: TopMatches } | { error: string };

/** Home's "Top matches": up to 5 best matches across the user's own listings, for the active mode. */
@Component({
  selector: 'app-top-matches-section',
  imports: [RouterLink, MatButtonModule, MatIcon, EmptyState, ResultsList, ProductResultCard, RequirementResultCard],
  template: `
    <section class="section" aria-labelledby="top-matches-heading">
      <div class="heading">
        <div class="text">
          <h2 id="top-matches-heading">Top matches</h2>
          <p class="subtitle">{{ copy().subtitle }}</p>
        </div>
        @if (count() > 0) {
          <a mat-button routerLink="/search">
            See all
            <mat-icon iconPositionEnd aria-hidden="true">arrow_forward</mat-icon>
          </a>
        }
      </div>

      <app-results-list
        [status]="status()"
        [count]="count()"
        [totalCount]="count()"
        [error]="loadError()"
        errorTitle="Couldn't load your matches"
        loadingLabel="Loading your matches…"
        [columns]="3"
        (retry)="retry.next()"
      >
        @for (product of top()?.products ?? []; track product.id) {
          <li><app-product-result-card [product]="product" /></li>
        }
        @for (requirement of top()?.requirements ?? []; track requirement.id) {
          <li><app-requirement-result-card [requirement]="requirement" /></li>
        }
        <div resultsEmpty class="empty">
          @if (top()?.hasOwnListings === false) {
            <app-empty-state icon="auto_awesome" [title]="copy().noListings.title" [compact]="true"
              message="We match what you post with the other side of the market.">
              <div emptyStateActions>
                <a mat-flat-button [routerLink]="copy().noListings.link">{{ copy().noListings.label }}</a>
              </div>
            </app-empty-state>
          } @else {
            <app-empty-state icon="hourglass_empty" title="No matches yet" [message]="copy().none" [compact]="true">
              <div emptyStateActions>
                <a mat-stroked-button routerLink="/search">Search now</a>
              </div>
            </app-empty-state>
          }
        </div>
      </app-results-list>
    </section>
  `,
  styles: `
    .section {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
    }
    .heading {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-end;
      justify-content: space-between;
      gap: var(--jv-space-2);
    }
    .text {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-1);
    }
    h2 {
      font-size: var(--jv-font-size-lg);
    }
    .subtitle {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
    .empty {
      border: var(--jv-border-width) dashed var(--jv-color-border-strong);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TopMatchesSection {
  private readonly search = inject(SearchService);

  readonly mode = input.required<ActiveMode>();

  protected readonly copy = computed(() => COPY[this.mode()]);
  protected readonly status = signal<ResultsStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly top = signal<TopMatches | null>(null);
  protected readonly count = computed(() => (this.top()?.products.length ?? 0) + (this.top()?.requirements.length ?? 0));

  protected readonly retry = new Subject<void>();

  constructor() {
    merge(toObservable(this.mode), this.retry.pipe(map(() => this.mode())))
      .pipe(
        tap(() => {
          this.status.set('loading');
          this.loadError.set(null);
        }),
        switchMap((mode) =>
          this.search.topMatches(mode).pipe(
            map((top): Outcome => ({ top })),
            catchError((err: unknown) => of<Outcome>({ error: errorMessage(err) })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => {
        if ('error' in outcome) {
          this.loadError.set(outcome.error);
          this.status.set('error');
        } else {
          this.top.set(outcome.top);
          this.status.set('ready');
        }
      });
  }
}
