import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { Title } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';
import { Observable, catchError, filter, map, of, switchMap, tap } from 'rxjs';

import { DealAttention } from '../../core/deals/deal-attention.service';
import { formatMoney, formatUnitPrice, roleWord, termLines } from '../../core/deals/deal-format';
import { CounterRequest, DEAL_ERROR_CODES, DealDetail } from '../../core/deals/deal.models';
import { DealsService, problemCode } from '../../core/deals/deals.service';
import { errorMessage } from '../../core/forms/form-errors';
import { formatDateOnly, formatMoneyRange, formatQuantity } from '../../core/listings/listing-format';
import { pollWhileVisible } from '../../core/polling/poll-while-visible';
import { AlertBanner, Badge, EmptyState, PrimaryButton, Skeleton, TrustBadges, confirm } from '../../shared/ui';
import { DealStatusChip } from '../../shared/ui/deal-status/deal-status-chip';
import { TimeLeft } from '../../shared/ui/time-left/time-left';
import { ContactDetailsCard } from './contact-details-card';
import { CounterForm } from './counter-form';
import { DealOutcomePanel } from './deal-outcome';
import { OfferTimeline } from './offer-timeline';
import type { DealNotice } from './request-quote';
import { ReportButton } from './report';
import { SummaryPdfButton } from './summary-pdf-button';

type PageStatus = 'loading' | 'ready' | 'not-found' | 'error';
type Action = 'accept' | 'decline' | 'cancel' | 'counter';

/**
 * /deals/:id for the two members of a deal. Shows the product snapshot, the current offer with the
 * actions the API allows (Accept, Counter, Decline or Cancel; otherwise who we're waiting for and the
 * time left), the full offer history, and once finalized the agreed terms and the other party's contact
 * details. Refreshes every 30 seconds while visible and says so when the other party has acted.
 */
@Component({
  selector: 'app-deal-page',
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatIcon,
    AlertBanner,
    Badge,
    EmptyState,
    PrimaryButton,
    Skeleton,
    DealStatusChip,
    TimeLeft,
    ContactDetailsCard,
    CounterForm,
    OfferTimeline,
    ReportButton,
    DealOutcomePanel,
    SummaryPdfButton,
    TrustBadges,
  ],
  templateUrl: './deal-page.html',
  styleUrl: './deal-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DealPage {
  private readonly deals = inject(DealsService);
  private readonly attention = inject(DealAttention);
  private readonly dialog = inject(MatDialog);
  private readonly title = inject(Title);

  /** Route parameter. */
  readonly id = input.required<string>();

  protected readonly status = signal<PageStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly deal = signal<DealDetail | null>(null);
  /** A short message at the top: after a quote request, an action, or the other party's move. */
  protected readonly notice = signal<string | null>(
    (inject(Router).getCurrentNavigation()?.extras.state as DealNotice | undefined)?.notice ?? null,
  );
  protected readonly actionError = signal<string | null>(null);
  protected readonly busy = signal<Action | null>(null);
  protected readonly countering = signal(false);

  private readonly counterForm = viewChild(CounterForm);

  protected readonly other = computed(() => {
    const deal = this.deal();
    return deal ? roleWord(deal.counterparty.role) : '';
  });
  protected readonly can = computed(() => new Set(this.deal()?.availableActions ?? []));
  protected readonly latest = computed(() => {
    const offers = this.deal()?.offers ?? [];
    return offers.length ? offers.reduce((a, b) => (b.sequence > a.sequence ? b : a)) : null;
  });
  protected readonly currentLines = computed(() => {
    const deal = this.deal();
    return deal ? termLines(deal.currentTerms, deal.product.unitSymbol) : [];
  });
  protected readonly agreedLines = computed(() => {
    const deal = this.deal();
    return deal?.agreed ? termLines(deal.agreed, deal.product.unitSymbol) : [];
  });
  protected readonly listed = computed(() => {
    const p = this.deal()?.product;
    return p ? `${formatMoneyRange(p.priceMin, p.priceMax)} / ${p.unitSymbol} · minimum order ${formatQuantity(p.minOrderQty, p.unitSymbol)}` : '';
  });
  protected readonly neededBy = computed(() => {
    const date = this.deal()?.neededBy;
    return date ? formatDateOnly(date) : null;
  });
  protected readonly closedMessage = computed(() => {
    const deal = this.deal();
    const latest = this.latest();
    if (!deal || !latest) {
      return '';
    }
    switch (deal.status) {
      case 'Declined':
        return latest.isMine ? `The ${this.other()} declined your offer.` : 'You declined this offer.';
      case 'Cancelled':
        return latest.isMine ? 'You cancelled this deal.' : `The ${this.other()} cancelled this deal.`;
      case 'Expired':
        return latest.isMine ? `The ${this.other()} didn't reply in time.` : "The offer wasn't answered in time.";
      default:
        return '';
    }
  });

  constructor() {
    // First load on every id change; silent refreshes while visible.
    toObservable(this.id)
      .pipe(
        tap(() => {
          this.status.set('loading');
          this.loadError.set(null);
          this.countering.set(false);
        }),
        switchMap((id) => this.fetch(id)),
        takeUntilDestroyed(),
      )
      .subscribe((result) => this.show(result));

    pollWhileVisible()
      .pipe(
        filter(() => this.status() === 'ready' && this.busy() === null),
        switchMap(() => this.deals.get(this.id()).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(),
      )
      .subscribe((fresh) => fresh && this.refreshed(fresh));
  }

  protected outcomeUpdated({ deal, message }: { deal: DealDetail; message: string }): void {
    this.deal.set(deal);
    this.notice.set(message);
  }

  protected reload(): void {
    this.status.set('loading');
    this.fetch(this.id()).subscribe((result) => this.show(result));
  }

  protected startCounter(): void {
    this.actionError.set(null);
    this.countering.set(true);
  }

  protected sendCounter(request: CounterRequest): void {
    this.run('counter', this.deals.counter(this.id(), request), 'Counter-offer sent.');
  }

  protected accept(): void {
    const deal = this.deal()!;
    const terms = deal.currentTerms;
    const price = formatUnitPrice(terms.pricePerUnit, deal.product.unitSymbol);
    const total = terms.total === null ? '' : ` (total ${formatMoney(terms.total)})`;
    confirm(this.dialog, {
      title: 'Accept and finalize the deal?',
      message:
        `You agree to ${formatQuantity(terms.quantity, deal.product.unitSymbol)} at ${price}${total}. ` +
        `This finalizes the deal: no more changes, and you and the ${this.other()} will see each other's name and contact details.`,
      confirmLabel: 'Accept and finalize',
    })
      .pipe(filter(Boolean))
      .subscribe(() => this.run('accept', this.deals.act(this.id(), 'accept'), 'Deal finalized. Contact details are below.'));
  }

  protected decline(): void {
    confirm(this.dialog, {
      title: 'Decline this offer?',
      message: `This closes the deal. The ${this.other()} can't reply to it any more.`,
      confirmLabel: 'Decline',
    })
      .pipe(filter(Boolean))
      .subscribe(() => this.run('decline', this.deals.act(this.id(), 'decline'), 'You declined the offer. The deal is closed.'));
  }

  protected cancel(): void {
    confirm(this.dialog, {
      title: 'Cancel this deal?',
      message: `This withdraws your offer and closes the deal. The ${this.other()} will be told.`,
      confirmLabel: 'Cancel deal',
      cancelLabel: 'Keep deal',
    })
      .pipe(filter(Boolean))
      .subscribe(() => this.run('cancel', this.deals.act(this.id(), 'cancel'), 'You cancelled the deal.'));
  }

  /** Sends an action. On a conflict (the other party moved, the offer expired) reloads with the reason. */
  private run(action: Action, request: Observable<DealDetail>, done: string): void {
    this.busy.set(action);
    this.actionError.set(null);
    request.subscribe({
      next: (deal) => {
        this.busy.set(null);
        this.countering.set(false);
        this.deal.set(deal);
        this.notice.set(done);
        this.attention.refresh();
      },
      error: (err: unknown) => {
        this.busy.set(null);
        if (err instanceof HttpErrorResponse && err.status === 409) {
          this.countering.set(false);
          this.notice.set(problemCode(err) === DEAL_ERROR_CODES.changed ? 'The deal just changed. Here is the latest.' : errorMessage(err));
          this.reload();
          this.attention.refresh();
        } else if (action === 'counter' && err instanceof HttpErrorResponse && err.status === 400) {
          this.counterForm()?.showError(err);
        } else if (err instanceof HttpErrorResponse && err.status === 404) {
          this.status.set('not-found');
        } else {
          this.actionError.set(errorMessage(err));
        }
      },
    });
  }

  /** A silent refresh: if the other party acted meanwhile, say so (and drop a half-written counter). */
  private refreshed(fresh: DealDetail): void {
    const current = this.deal();
    if (!current) {
      return;
    }
    if (fresh.lastActivityAt === current.lastActivityAt && fresh.status === current.status) {
      // Outcomes don't change the activity time: show the other party's report without a banner.
      if (fresh.outcome.status !== current.outcome.status || fresh.outcome.reason !== current.outcome.reason) {
        this.deal.set(fresh);
      }
      return;
    }
    const other = roleWord(fresh.counterparty.role);
    const message =
      fresh.status === 'Finalized'
        ? `The ${other} accepted. The deal is finalized.`
        : fresh.status === 'Open'
          ? `The ${other} just responded.`
          : `This deal is now ${fresh.status.toLowerCase()}.`;
    this.countering.set(false);
    this.deal.set(fresh);
    this.notice.set(message);
    this.attention.refresh();
  }

  private fetch(id: string): Observable<{ deal: DealDetail } | { status: 'not-found' } | { status: 'error'; message: string }> {
    return this.deals.get(id).pipe(
      map((deal) => ({ deal })),
      catchError((err: unknown) =>
        of(
          err instanceof HttpErrorResponse && (err.status === 404 || err.status === 400)
            ? ({ status: 'not-found' } as const)
            : ({ status: 'error', message: errorMessage(err) } as const),
        ),
      ),
    );
  }

  private show(result: { deal: DealDetail } | { status: 'not-found' } | { status: 'error'; message: string }): void {
    if ('deal' in result) {
      this.deal.set(result.deal);
      this.status.set('ready');
      this.title.setTitle(`${result.deal.dealNumber} · ${result.deal.product.title} | JodVyapar`);
    } else if (result.status === 'error') {
      this.loadError.set(result.message);
      this.status.set('error');
    } else {
      this.status.set('not-found');
    }
  }
}
