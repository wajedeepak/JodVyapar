import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

import type { OwnerSummary } from '../../../core/search/search.models';
import { Avatar } from '../avatar/avatar';
import { Badge } from '../badge/badge';

/**
 * Who is behind a listing, in one line for a result card: name, company, verification ticks and a
 * "View profile" link. No contact details exist on OwnerSummary, so none can be shown.
 */
@Component({
  selector: 'app-owner-line',
  imports: [RouterLink, MatIcon],
  template: `
    <p class="owner">
      <span class="name">{{ owner().fullName }}</span>
      <span class="company">{{ owner().companyName }}</span>
      @if (owner().isGstinVerified) {
        <span class="tick"><mat-icon aria-hidden="true">verified</mat-icon>GSTIN verified</span>
      }
    </p>
    <a class="profile-link" [routerLink]="['/profile', owner().userId]">
      View profile<span class="jv-sr-only"> of {{ owner().companyName }}</span>
    </a>
  `,
  styles: `
    :host {
      display: flex;
      flex-wrap: wrap;
      align-items: baseline;
      justify-content: space-between;
      gap: var(--jv-space-1) var(--jv-space-3);
      font-size: var(--jv-font-size-sm);
    }
    .owner {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--jv-space-1) var(--jv-space-2);
      min-width: 0;
    }
    .name {
      font-weight: var(--jv-font-weight-semibold);
    }
    .company {
      color: var(--jv-color-text-muted);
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
    .profile-link {
      font-weight: var(--jv-font-weight-medium);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OwnerLine {
  readonly owner = input.required<OwnerSummary>();
}

/**
 * The seller or buyer panel of a listing page: avatar, name, company, location, verification badges,
 * "View profile" and the Message button (disabled, "Coming soon", until messaging exists).
 */
@Component({
  selector: 'app-owner-card',
  imports: [RouterLink, MatButtonModule, MatIcon, Avatar, Badge],
  template: `
    <h2 class="heading">{{ heading() }}</h2>
    <div class="who">
      <app-avatar [name]="owner().fullName" />
      <div class="identity">
        <p class="name">{{ owner().fullName }}</p>
        <p class="company">{{ owner().companyName }}</p>
        <p class="meta"><mat-icon aria-hidden="true">place</mat-icon>{{ owner().cityName }}, {{ owner().stateName }}</p>
      </div>
    </div>
    <div class="badges">
      @if (owner().isEmailVerified) {
        <app-badge variant="success" icon="verified">Email verified</app-badge>
      }
      @if (owner().isGstinVerified) {
        <app-badge variant="success" icon="verified">GSTIN verified</app-badge>
      } @else {
        <app-badge icon="receipt_long">GSTIN not verified</app-badge>
      }
    </div>
    <div class="actions">
      @if (!isOwn()) {
        <button mat-flat-button type="button" disabled aria-describedby="owner-message-hint">
          <mat-icon aria-hidden="true">chat_bubble_outline</mat-icon>
          Message
        </button>
        <span id="owner-message-hint" class="hint">Coming soon</span>
      }
      <a mat-stroked-button [routerLink]="['/profile', owner().userId]">View profile</a>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
      padding: var(--jv-space-5);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
    .heading {
      font-size: var(--jv-font-size-md);
    }
    .who {
      display: flex;
      align-items: center;
      gap: var(--jv-space-3);
    }
    .identity {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-1);
      min-width: 0;
    }
    .name {
      font-weight: var(--jv-font-weight-semibold);
    }
    .company {
      color: var(--jv-color-text-muted);
      overflow-wrap: anywhere;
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
    .actions {
      display: flex;
      flex-direction: column;
      align-items: stretch;
      gap: var(--jv-space-2);
    }
    .hint {
      margin-top: calc(-1 * var(--jv-space-1));
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      text-align: center;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OwnerCard {
  readonly owner = input.required<OwnerSummary>();
  /** "About the seller" or "About the buyer". */
  readonly heading = input.required<string>();
  /** The viewer's own listing: no Message button. */
  readonly isOwn = input(false);
}
