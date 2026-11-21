import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';

import type { SellerSummary } from '../../../core/search/search.models';
import { Badge } from '../badge/badge';

/**
 * The seller of a product, in one line for a result card: "Seller in {City}, {State}", a GSTIN tick and
 * member-since. Identities are hidden until a deal is finalized, so there is no name and no profile link.
 */
@Component({
  selector: 'app-seller-line',
  imports: [DatePipe, MatIcon],
  template: `
    <p class="seller">
      <span class="where">Seller in {{ seller().cityName }}, {{ seller().stateName }}</span>
      @if (seller().isGstinVerified) {
        <span class="tick"><mat-icon aria-hidden="true">verified</mat-icon>GSTIN verified</span>
      }
    </p>
    <p class="since">Member since {{ seller().memberSince | date: 'MMM y' }}</p>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-1);
      font-size: var(--jv-font-size-sm);
    }
    .seller {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--jv-space-1) var(--jv-space-2);
      min-width: 0;
    }
    .where {
      font-weight: var(--jv-font-weight-medium);
      overflow-wrap: anywhere;
    }
    .tick {
      display: inline-flex;
      align-items: center;
      gap: var(--jv-space-1);
      color: var(--jv-color-success);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-medium);
    }
    mat-icon {
      width: var(--jv-font-size-sm);
      height: var(--jv-font-size-sm);
      font-size: var(--jv-font-size-sm);
    }
    .since {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SellerLine {
  readonly seller = input.required<SellerSummary>();
}

/**
 * The "About the seller" panel of the product page: location, verification badges and member-since.
 * No name, company, contact details or profile link. Put actions (Request quote) in the slot.
 */
@Component({
  selector: 'app-seller-card',
  imports: [DatePipe, MatIcon, Badge],
  template: `
    <h2 class="heading">About the seller</h2>
    <p class="meta"><mat-icon aria-hidden="true">place</mat-icon>Seller in {{ seller().cityName }}, {{ seller().stateName }}</p>
    <p class="meta"><mat-icon aria-hidden="true">event</mat-icon>Member since {{ seller().memberSince | date: 'MMMM y' }}</p>
    <div class="badges">
      @if (seller().isEmailVerified) {
        <app-badge variant="success" icon="verified">Email verified</app-badge>
      }
      @if (seller().isGstinVerified) {
        <app-badge variant="success" icon="verified">GSTIN verified</app-badge>
      } @else {
        <app-badge icon="receipt_long">GSTIN not verified</app-badge>
      }
    </div>
    <p class="note">The seller's name and contact details are shared once a deal is finalized.</p>
    <ng-content />
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      padding: var(--jv-space-5);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
    .heading {
      font-size: var(--jv-font-size-md);
    }
    .meta {
      display: flex;
      align-items: center;
      gap: var(--jv-space-1);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);

      mat-icon {
        width: var(--jv-icon-size-sm);
        height: var(--jv-icon-size-sm);
        font-size: var(--jv-icon-size-sm);
      }
    }
    .badges {
      display: flex;
      flex-wrap: wrap;
      gap: var(--jv-space-2);
    }
    .note {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      line-height: var(--jv-line-height-snug);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SellerCard {
  readonly seller = input.required<SellerSummary>();
}
