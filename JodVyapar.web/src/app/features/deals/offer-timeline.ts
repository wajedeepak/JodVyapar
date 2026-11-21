import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';

import { changedTerms, formatMoney, formatUnitPrice, totalOf } from '../../core/deals/deal-format';
import { DealOffer, OfferStatus } from '../../core/deals/deal.models';
import { formatQuantity } from '../../core/listings/listing-format';
import { Badge, BadgeVariant } from '../../shared/ui';

const OFFER_STATUS: Record<OfferStatus, { label: string; variant: BadgeVariant }> = {
  Pending: { label: 'Waiting for a reply', variant: 'info' },
  Accepted: { label: 'Accepted', variant: 'success' },
  Superseded: { label: 'Countered', variant: 'neutral' },
  Declined: { label: 'Declined', variant: 'neutral' },
  Expired: { label: 'Expired', variant: 'warning' },
  Withdrawn: { label: 'Withdrawn', variant: 'neutral' },
};

interface TimelineEntry {
  offer: DealOffer;
  who: string;
  title: string;
  quantity: string;
  price: string;
  total: string | null;
  changed: Set<'quantity' | 'price' | 'quality'>;
  status: { label: string; variant: BadgeVariant };
}

/**
 * Every offer of a deal, oldest first: who made it and when, quantity, price, quality and note. Terms
 * that changed from the previous offer are highlighted (and announced as "changed" to screen readers).
 */
@Component({
  selector: 'app-offer-timeline',
  imports: [DatePipe, MatIcon, Badge],
  template: `
    <ol class="timeline">
      @for (entry of entries(); track entry.offer.id) {
        <li class="entry" [class.is-mine]="entry.offer.isMine">
          <span class="dot" aria-hidden="true"><mat-icon>{{ entry.offer.sequence === 1 ? 'request_quote' : 'swap_horiz' }}</mat-icon></span>
          <div class="content">
            <div class="head">
              <p class="title">{{ entry.title }} <span class="who">by {{ entry.who }}</span></p>
              <app-badge [variant]="entry.status.variant">{{ entry.status.label }}</app-badge>
            </div>
            <p class="when">{{ entry.offer.createdAt | date: 'd MMM y, h:mm a' }}</p>
            <dl class="terms">
              <div [class.changed]="entry.changed.has('quantity')">
                <dt>Quantity</dt>
                <dd>{{ entry.quantity }}@if (entry.changed.has('quantity')) {<span class="jv-sr-only"> (changed)</span>}</dd>
              </div>
              <div [class.changed]="entry.changed.has('price')">
                <dt>Price</dt>
                <dd>{{ entry.price }}@if (entry.changed.has('price')) {<span class="jv-sr-only"> (changed)</span>}</dd>
              </div>
              @if (entry.total; as total) {
                <div>
                  <dt>Total</dt>
                  <dd>{{ total }}</dd>
                </div>
              }
              <div class="wide" [class.changed]="entry.changed.has('quality')">
                <dt>Quality</dt>
                <dd>{{ entry.offer.quality }}@if (entry.changed.has('quality')) {<span class="jv-sr-only"> (changed)</span>}</dd>
              </div>
            </dl>
            @if (entry.offer.isBelowMoq) {
              <p class="flag"><mat-icon aria-hidden="true">info</mat-icon>Below minimum order</p>
            }
            @if (entry.offer.note; as note) {
              <p class="note">“{{ note }}”</p>
            }
          </div>
        </li>
      }
    </ol>
  `,
  styles: `
    .timeline {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .entry {
      position: relative;
      display: flex;
      gap: var(--jv-space-3);

      &:not(:last-child)::before {
        content: '';
        position: absolute;
        top: var(--jv-space-10);
        bottom: calc(-1 * var(--jv-space-4));
        left: calc(var(--jv-space-5) - var(--jv-border-width));
        border-left: var(--jv-border-width-strong) solid var(--jv-color-border);
      }
    }
    .dot {
      display: inline-flex;
      flex: none;
      align-items: center;
      justify-content: center;
      width: var(--jv-space-10);
      height: var(--jv-space-10);
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-surface-muted);
      color: var(--jv-color-text-muted);
    }
    .is-mine .dot {
      background: var(--jv-color-primary-soft);
      color: var(--jv-color-primary);
    }
    .content {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--jv-space-2);
      min-width: 0;
      padding: var(--jv-space-3) var(--jv-space-4);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-md);
      background: var(--jv-color-surface);
    }
    .head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--jv-space-2);
    }
    .title {
      font-weight: var(--jv-font-weight-semibold);
    }
    .who,
    .when {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-regular);
    }
    .terms {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(calc(var(--jv-space-16) * 2), 1fr));
      gap: var(--jv-space-2);
      margin: 0;
      font-size: var(--jv-font-size-sm);

      div {
        min-width: 0;
        padding: var(--jv-space-1) var(--jv-space-2);
        border-radius: var(--jv-radius-sm);
      }

      .wide {
        grid-column: 1 / -1;
      }

      .changed {
        background: var(--jv-color-warning-soft);
      }
    }
    dt {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
    }
    dd {
      margin: 0;
      overflow-wrap: anywhere;
    }
    .flag {
      display: inline-flex;
      align-items: center;
      gap: var(--jv-space-1);
      color: var(--jv-color-warning);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-medium);

      mat-icon {
        width: var(--jv-font-size-sm);
        height: var(--jv-font-size-sm);
        font-size: var(--jv-font-size-sm);
      }
    }
    .note {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
      font-style: italic;
      overflow-wrap: anywhere;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OfferTimeline {
  readonly offers = input.required<DealOffer[]>();
  readonly unitSymbol = input.required<string>();

  protected readonly entries = computed<TimelineEntry[]>(() => {
    const offers = [...this.offers()].sort((a, b) => a.sequence - b.sequence);
    const unit = this.unitSymbol();
    return offers.map((offer, i) => {
      const total = totalOf(offer.quantity, offer.pricePerUnit);
      return {
        offer,
        who: offer.isMine ? 'you' : `the ${offer.offeredBy.toLowerCase()}`,
        title: offer.sequence === 1 ? 'Quote request' : `Counter-offer ${offer.sequence - 1}`,
        quantity: formatQuantity(offer.quantity, unit),
        price: formatUnitPrice(offer.pricePerUnit, unit),
        total: total === null ? null : formatMoney(total),
        changed: changedTerms(offer, offers[i - 1]),
        status: OFFER_STATUS[offer.status],
      };
    });
  });
}
