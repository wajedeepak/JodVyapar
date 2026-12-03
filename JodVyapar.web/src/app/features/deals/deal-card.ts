import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

import { formatMoney, formatUnitPrice } from '../../core/deals/deal-format';
import { DealSummary } from '../../core/deals/deal.models';
import { formatQuantity } from '../../core/listings/listing-format';
import { DealStatusChip } from '../../shared/ui/deal-status/deal-status-chip';
import { OutcomeChip } from '../../shared/ui/deal-status/outcome-chip';
import { TimeLeft } from '../../shared/ui/time-left/time-left';

/**
 * One deal in a list (Deals tab, Home): product with image, deal number, "You are the buyer/seller", the
 * other party as "Seller in {City}, {State}" (their name once finalized), current terms, status and the
 * time left on an open offer. The whole card links to /deals/:id.
 */
@Component({
  selector: 'app-deal-card',
  imports: [RouterLink, MatIcon, DealStatusChip, OutcomeChip, TimeLeft],
  template: `
    <div class="media" aria-hidden="true">
      @if (deal().product.imageUrl; as url) {
        <img [src]="url" alt="" loading="lazy" />
      } @else {
        <mat-icon>image</mat-icon>
      }
    </div>
    <div class="body">
      <div class="top">
        <span class="number">{{ deal().dealNumber }}</span>
        <span class="chips">
          <app-deal-status-chip [status]="deal().status" [isMyTurn]="deal().isMyTurn" />
          @if (deal().status === 'Finalized') {
            <app-outcome-chip [outcome]="deal().outcome" />
          }
        </span>
      </div>
      <h3 class="title">
        <a class="title-link" [routerLink]="['/deals', deal().id]">{{ deal().product.title }}</a>
      </h3>
      <p class="who">
        You are the {{ deal().myRole === 'Buyer' ? 'buyer' : 'seller' }} ·
        @if (deal().counterparty.contact; as contact) {
          {{ contact.companyName }}, {{ contact.cityName }}
        } @else {
          {{ deal().counterparty.role }} in {{ deal().counterparty.cityName }}, {{ deal().counterparty.stateName }}
        }
      </p>
      <dl class="terms">
        <div><dt>Quantity</dt><dd>{{ quantity() }}</dd></div>
        <div><dt>Price</dt><dd>{{ price() }}</dd></div>
        <div><dt>Total</dt><dd class="total">{{ total() }}</dd></div>
        <div class="wide"><dt>Quality</dt><dd>{{ terms().quality }}</dd></div>
      </dl>
      @if (deal().status === 'Open' && deal().expiresAt; as expiresAt) {
        <app-time-left [expiresAt]="expiresAt" />
      }
    </div>
  `,
  styles: `
    @use 'breakpoints' as bp;

    :host {
      position: relative;
      display: flex;
      gap: var(--jv-space-3);
      height: 100%;
      padding: var(--jv-space-4);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
      transition: var(--jv-transition-colors);

      &:hover {
        border-color: var(--jv-color-primary-border);
        box-shadow: var(--jv-shadow-md);
      }

      &:has(.title-link:focus-visible) {
        outline: var(--jv-focus-outline);
        outline-offset: var(--jv-focus-outline-offset);
      }
    }
    :host(.is-my-turn) {
      border-color: var(--jv-color-primary-border);
    }
    .media {
      display: flex;
      flex: none;
      align-items: center;
      justify-content: center;
      width: var(--jv-space-16);
      height: var(--jv-space-16);
      overflow: hidden;
      border-radius: var(--jv-radius-md);
      background: var(--jv-color-surface-muted);
      color: var(--jv-color-text-subtle);

      img {
        width: 100%;
        height: 100%;
        object-fit: cover;
      }
    }
    .body {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--jv-space-2);
      min-width: 0;
    }
    .top {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--jv-space-2);
    }
    .chips {
      display: inline-flex;
      flex-wrap: wrap;
      gap: var(--jv-space-1);
    }
    .number {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-semibold);
    }
    .title {
      font-size: var(--jv-font-size-md);
      line-height: var(--jv-line-height-snug);
      overflow-wrap: anywhere;
    }
    .title-link {
      color: var(--jv-color-text);
      text-decoration: none;

      &::after {
        content: '';
        position: absolute;
        inset: 0;
      }

      &:hover {
        color: var(--jv-color-primary);
      }

      &:focus-visible {
        outline: none;
      }
    }
    .who {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
      overflow-wrap: anywhere;
    }
    .terms {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: var(--jv-space-2);
      margin: 0;
      font-size: var(--jv-font-size-sm);

      div {
        min-width: 0;
      }

      .wide {
        grid-column: 1 / -1;
      }

      @include bp.up(sm) {
        grid-template-columns: repeat(3, minmax(0, 1fr));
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
    .total {
      font-weight: var(--jv-font-weight-semibold);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.is-my-turn]': 'deal().status === "Open" && deal().isMyTurn' },
})
export class DealCard {
  readonly deal = input.required<DealSummary>();

  /** Agreed terms once finalized are the latest offer's, so current terms work for every status. */
  protected readonly terms = computed(() => this.deal().currentTerms);
  protected readonly quantity = computed(() => formatQuantity(this.terms().quantity, this.deal().product.unitSymbol));
  protected readonly price = computed(() => formatUnitPrice(this.terms().pricePerUnit, this.deal().product.unitSymbol));
  protected readonly total = computed(() => {
    const total = this.terms().total;
    return total === null ? '–' : formatMoney(total);
  });
}
