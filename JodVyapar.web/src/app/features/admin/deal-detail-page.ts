import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';

import { AdminDealDetail, AdminParty } from '../../core/admin/admin.models';
import { AdminService } from '../../core/admin/admin.service';
import { termLines } from '../../core/deals/deal-format';
import { DealOffer } from '../../core/deals/deal.models';
import { formatDateOnly, formatMoneyRange, formatQuantity } from '../../core/listings/listing-format';
import { OUTCOME_BADGES } from '../../core/deals/deal-format';
import { AlertBanner, Badge, DealStatusChip, EmptyState, OutcomeChip, Skeleton } from '../../shared/ui';
import { OfferTimeline } from '../deals/offer-timeline';
import { SummaryPdfButton } from '../deals/summary-pdf-button';
import { ListingDetailBase } from '../search/listing-detail-base';

/**
 * /admin/deals/:id: the product snapshot, both parties' full details, the agreed or latest terms and the whole
 * offer timeline. Finalized deals show the outcome and its history, and link to the printable summary and the PDF.
 */
@Component({
  selector: 'app-admin-deal-page',
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatIcon,
    AlertBanner,
    Badge,
    DealStatusChip,
    EmptyState,
    OfferTimeline,
    OutcomeChip,
    Skeleton,
    SummaryPdfButton,
  ],
  template: `
    <div class="page">
      <a class="back" routerLink="/admin/deals"><mat-icon aria-hidden="true">arrow_back</mat-icon>Deals</a>
      @switch (status()) {
        @case ('loading') {
          <div aria-busy="true"><span class="jv-sr-only" role="status">Loading deal…</span><app-skeleton shape="block" /></div>
        }
        @case ('not-found') {
          <app-empty-state icon="handshake" title="Deal not found" message="This deal doesn't exist." [headingLevel]="1" />
        }
        @case ('error') {
          <h1 class="jv-sr-only">Deal</h1>
          <app-alert-banner type="error" title="Couldn't load this deal">
            <p>{{ loadError() }}</p>
            <button mat-button type="button" class="jv-banner-action" (click)="reload()">Retry</button>
          </app-alert-banner>
        }
        @case ('ready') {
          @if (detail(); as d) {
            <header class="panel">
              <div class="toolbar">
                <div>
                  <p class="muted">{{ d.dealNumber }}</p>
                  <h1>{{ d.product.title }}</h1>
                  <p class="muted">{{ d.product.categoryName }} · listed at {{ listed() }}</p>
                </div>
                <div class="actions">
                  <app-deal-status-chip [status]="d.status" />
                  @if (d.status === 'Finalized') {
                    <app-outcome-chip [outcome]="d.outcome" />
                    <a mat-flat-button [routerLink]="['/admin/deals', d.id, 'summary']">
                      <mat-icon aria-hidden="true">description</mat-icon>Deal summary
                    </a>
                    <app-summary-pdf-button [dealId]="d.id" [dealNumber]="d.dealNumber" />
                  }
                </div>
              </div>
              <dl class="details">
                <dt>Requested</dt><dd>{{ d.createdAt | date: 'd MMM y, h:mm a' }}</dd>
                @if (d.finalizedAt) {
                  <dt>Finalized</dt><dd>{{ d.finalizedAt | date: 'd MMM y, h:mm a' }}</dd>
                }
                @if (d.closedAt) {
                  <dt>Closed</dt><dd>{{ d.closedAt | date: 'd MMM y, h:mm a' }}{{ d.closeReason ? ' · ' + d.closeReason : '' }}</dd>
                }
                <dt>Delivery</dt><dd>{{ d.deliveryCityName }}, {{ d.deliveryStateName }}{{ d.neededBy ? ', needed by ' + dateOnly(d.neededBy) : '' }}</dd>
                <dt>Counter-offers</dt><dd>{{ d.counterCount }}</dd>
                @if (d.status === 'Open') {
                  <dt>Whose turn</dt><dd>{{ turn() }}</dd>
                }
              </dl>
            </header>

            <section class="panel" aria-labelledby="terms-heading">
              <h2 id="terms-heading">{{ d.agreed ? 'Agreed terms' : 'Latest terms' }}</h2>
              <dl class="details">
                @for (line of lines(); track line.label) {
                  <dt>{{ line.label }}</dt><dd>{{ line.value }}</dd>
                }
              </dl>
            </section>

            @if (d.status === 'Finalized') {
              <section class="panel" aria-labelledby="outcome-heading">
                <h2 id="outcome-heading">Outcome</h2>
                <dl class="details">
                  <dt>Outcome</dt>
                  <dd>{{ outcomeLabel(d.outcome) }}{{ d.outcomeSetBy ? ' (reported by the ' + d.outcomeSetBy.toLowerCase() + ')' : '' }}</dd>
                  @if (d.outcomeReason) {
                    <dt>Reason</dt><dd>{{ d.outcomeReason }}</dd>
                  }
                  @if (d.outcomeSetAt) {
                    <dt>Reported</dt><dd>{{ d.outcomeSetAt | date: 'd MMM y, h:mm a' }}</dd>
                  }
                </dl>
                @if (d.outcomeHistory.length) {
                  <h3 class="small muted">Changes</h3>
                  <ol class="list">
                    @for (change of d.outcomeHistory; track $index) {
                      <li>
                        <span>
                          {{ change.setBy }}: {{ outcomeLabel(change.previous) }} → <strong>{{ outcomeLabel(change.outcome) }}</strong>
                        </span>
                        <span class="muted small">{{ change.at | date: 'd MMM y, h:mm a' }}</span>
                      </li>
                    }
                  </ol>
                } @else {
                  <p class="muted small">Neither party has reported the outcome yet.</p>
                }
              </section>
            }

            <div class="grid-2">
              @for (party of [d.buyer, d.seller]; track party.userId) {
                <section class="panel" [attr.aria-label]="party.role">
                  <h2>{{ party.role }}</h2>
                  <dl class="details">
                    <dt>Name</dt><dd><a [routerLink]="['/admin/users', party.userId]">{{ party.fullName }}</a></dd>
                    <dt>Company</dt><dd>{{ party.companyName }}</dd>
                    <dt>Email</dt><dd><a [href]="'mailto:' + party.email">{{ party.email }}</a></dd>
                    <dt>Mobile</dt><dd>+91 {{ party.mobile }}</dd>
                    <dt>GSTIN</dt><dd>{{ party.gstin ?? '–' }}</dd>
                    <dt>Location</dt><dd>{{ party.cityName }}, {{ party.stateName }}</dd>
                  </dl>
                  <div class="badges">
                    @if (party.isDocumentsVerified) {
                      <app-badge variant="success" icon="verified">Documents verified</app-badge>
                    }
                    @if (party.isGstinVerified) {
                      <app-badge variant="success" icon="verified">GSTIN verified</app-badge>
                    }
                    <app-badge>Member since {{ party.memberSince | date: 'MMM y' }}</app-badge>
                  </div>
                </section>
              }
            </div>

            <section class="panel" aria-labelledby="history-heading">
              <h2 id="history-heading">Offer timeline</h2>
              <app-offer-timeline [offers]="offers()" [unitSymbol]="d.product.unitSymbol" />
            </section>
          }
        }
      }
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminDealPage extends ListingDetailBase<AdminDealDetail> {
  private readonly admin = inject(AdminService);

  protected readonly dateOnly = formatDateOnly;

  /** The member timeline component, with "you" never applying to an admin. */
  protected readonly offers = computed<DealOffer[]>(() =>
    (this.detail()?.offers ?? []).map((o) => ({ ...o, isMine: false, status: o.status as DealOffer['status'] })),
  );

  protected readonly lines = computed(() => {
    const d = this.detail();
    return d ? termLines(d.agreed ?? d.currentTerms, d.product.unitSymbol) : [];
  });

  protected readonly listed = computed(() => {
    const p = this.detail()?.product;
    return p ? `${formatMoneyRange(p.priceMin, p.priceMax)} / ${p.unitSymbol}, MOQ ${formatQuantity(p.minOrderQty, p.unitSymbol)}` : '';
  });

  protected readonly turn = computed(() => {
    const d = this.detail();
    const party: AdminParty | undefined = d ? [d.buyer, d.seller].find((p) => p.userId === d.turnUserId) : undefined;
    return party ? `${party.role} (${party.companyName || party.fullName})` : '–';
  });

  protected outcomeLabel(outcome: string | null): string {
    return outcome ? (OUTCOME_BADGES[outcome as keyof typeof OUTCOME_BADGES]?.label ?? outcome) : '–';
  }

  protected fetch(id: string): Observable<AdminDealDetail> {
    return this.admin.deal(id);
  }

  protected pageTitle(deal: AdminDealDetail): string {
    return `${deal.dealNumber} | Admin`;
  }
}
