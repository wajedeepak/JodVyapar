import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subject, catchError, filter, map, of, switchMap } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { DealAttention } from '../../core/deals/deal-attention.service';
import { DEAL_BUCKETS, DealBucket, DealSummary } from '../../core/deals/deal.models';
import { DealsService } from '../../core/deals/deals.service';
import { errorMessage } from '../../core/forms/form-errors';
import { PagedResult } from '../../core/listings/listing.models';
import { pollWhileVisible } from '../../core/polling/poll-while-visible';
import { EmptyState, PageHeader, ResultsList, ResultsStatus } from '../../shared/ui';
import { DealCard } from './deal-card';

const PAGE_SIZE = 12;

const EMPTY: Record<DealBucket, { icon: string; title: string; message: string }> = {
  needsMyAction: { icon: 'task_alt', title: 'Nothing needs you right now', message: "When a buyer or seller sends you an offer, it'll be here." },
  waitingOnThem: { icon: 'hourglass_empty', title: 'Not waiting on anyone', message: 'Deals where the other party has to reply will be here.' },
  finalized: { icon: 'handshake', title: 'No finalized deals yet', message: "When an offer is accepted, the deal, the other party's contact details and its outcome will be here." },
  closed: { icon: 'inventory', title: 'No declined or expired deals', message: 'Declined, cancelled and expired deals will be here.' },
};

type Load = { bucket: DealBucket; pageSize: number; append: boolean };
type Outcome = { load: Load; result: PagedResult<DealSummary> } | { load: Load; error: string };

/**
 * /deals: the user's deals in four segments (Needs my action, Waiting on them, Finalized, Declined and expired), kept
 * in the URL (?bucket=). Refreshes every 30 seconds while the tab is visible, keeping what's loaded.
 */
@Component({
  selector: 'app-deals-page',
  imports: [RouterLink, MatButtonModule, MatButtonToggleModule, EmptyState, PageHeader, ResultsList, DealCard],
  template: `
    <div class="page">
      <app-page-header title="Deals" subtitle="Quotes and negotiations. Names and contact details are shared once a deal is finalized." />

      <mat-button-toggle-group class="segments" aria-label="Show deals" [value]="bucket()" (change)="setBucket($event.value)" hideSingleSelectionIndicator>
        @for (b of buckets; track b.value) {
          <mat-button-toggle [value]="b.value">
            {{ b.label }}
            @if (b.value === 'needsMyAction' && attention.count() > 0) {
              <span class="count">{{ attention.count() }}</span>
            }
          </mat-button-toggle>
        }
      </mat-button-toggle-group>

      <app-results-list
        [status]="status()"
        [count]="deals().length"
        [totalCount]="totalCount()"
        [error]="loadError()"
        errorTitle="Couldn't load your deals"
        loadingLabel="Loading deals…"
        [loadingMore]="loadingMore()"
        [loadMoreError]="loadMoreError()"
        (retry)="reload()"
        (loadMore)="loadMore()"
      >
        @for (deal of deals(); track deal.id) {
          <li><app-deal-card [deal]="deal" /></li>
        }
        <div resultsEmpty class="empty">
          <app-empty-state [icon]="empty().icon" [title]="empty().title" [message]="empty().message" [compact]="true">
            @if (bucket() !== 'finalized' && bucket() !== 'closed' && auth.activeMode() === 'Buyer') {
              <div emptyStateActions><a mat-flat-button routerLink="/search">Find products</a></div>
            }
          </app-empty-state>
        </div>
      </app-results-list>
    </div>
  `,
  styles: `
    .page {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
    }
    .segments {
      align-self: flex-start;
      max-width: 100%;
      overflow-x: auto;
      flex-wrap: nowrap;
    }
    .count {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: var(--jv-space-5);
      margin-left: var(--jv-space-1);
      padding: 0 var(--jv-space-1);
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-primary);
      color: var(--jv-color-on-primary);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-semibold);
      line-height: var(--jv-line-height-tight);
    }
    .empty {
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DealsPage {
  protected readonly auth = inject(AuthService);
  protected readonly attention = inject(DealAttention);
  private readonly service = inject(DealsService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly buckets = DEAL_BUCKETS;
  protected readonly bucket = toSignal(
    this.route.queryParamMap.pipe(
      map((params) => params.get('bucket')),
      map((value): DealBucket => (DEAL_BUCKETS.some((b) => b.value === value) ? (value as DealBucket) : 'needsMyAction')),
    ),
    { requireSync: true },
  );
  protected readonly empty = computed(() => EMPTY[this.bucket()]);

  protected readonly status = signal<ResultsStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly loadingMore = signal(false);
  protected readonly loadMoreError = signal<string | null>(null);
  protected readonly deals = signal<DealSummary[]>([]);
  protected readonly totalCount = signal(0);

  private readonly loads = new Subject<Load>();

  constructor() {
    this.loads
      .pipe(
        switchMap((load) =>
          this.service.list(load.bucket, load.append ? Math.floor(this.deals().length / PAGE_SIZE) + 1 : 1, load.pageSize).pipe(
            map((result): Outcome => ({ load, result })),
            catchError((err: unknown) => of<Outcome>({ load, error: errorMessage(err) })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => this.show(outcome));

    toObservable(this.bucket)
      .pipe(takeUntilDestroyed())
      .subscribe((bucket) => {
        this.status.set('loading');
        this.loads.next({ bucket, pageSize: PAGE_SIZE, append: false });
      });

    // Refresh what's on screen (up to 50 deals) without a loading state.
    pollWhileVisible()
      .pipe(
        filter(() => this.status() === 'ready' && !this.loadingMore()),
        takeUntilDestroyed(),
      )
      .subscribe(() => {
        this.loads.next({ bucket: this.bucket(), pageSize: Math.min(Math.max(this.deals().length, PAGE_SIZE), 50), append: false });
        this.attention.refresh();
      });
  }

  protected setBucket(bucket: DealBucket): void {
    this.router.navigate([], { relativeTo: this.route, queryParams: { bucket: bucket === 'needsMyAction' ? null : bucket }, replaceUrl: true });
  }

  protected reload(): void {
    this.status.set('loading');
    this.loads.next({ bucket: this.bucket(), pageSize: PAGE_SIZE, append: false });
  }

  protected loadMore(): void {
    this.loadingMore.set(true);
    this.loadMoreError.set(null);
    this.loads.next({ bucket: this.bucket(), pageSize: PAGE_SIZE, append: true });
  }

  private show(outcome: Outcome): void {
    if (outcome.load.bucket !== this.bucket()) {
      return;
    }
    if ('error' in outcome) {
      if (outcome.load.append) {
        this.loadingMore.set(false);
        this.loadMoreError.set(outcome.error);
      } else if (this.status() !== 'ready') {
        this.loadError.set(outcome.error);
        this.status.set('error');
      }
      return;
    }
    const { items, totalCount } = outcome.result;
    this.deals.update((current) => (outcome.load.append ? [...current, ...items] : items));
    this.totalCount.set(totalCount);
    this.loadingMore.set(false);
    this.status.set('ready');
  }
}
