import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';

import { UserRole } from '../../core/auth/auth.models';
import { Avatar, Badge, RoleBadges, TrustBadges } from '../../shared/ui';

/** Identity card at the top of My Profile: avatar, name, company, location, role and verification badges, member-since. */
@Component({
  selector: 'app-profile-header-card',
  imports: [DatePipe, MatIcon, Avatar, Badge, RoleBadges, TrustBadges],
  template: `
    <app-avatar [name]="fullName()" size="lg" />
    <div class="identity">
      <ng-content select="[profileTitle]" />
      @if (companyName(); as company) {
        <p class="company">{{ company }}</p>
      }
      @if (location(); as place) {
        <p class="meta"><mat-icon aria-hidden="true">place</mat-icon>{{ place }}</p>
      }
      @if (memberSince(); as since) {
        <p class="meta"><mat-icon aria-hidden="true">event</mat-icon>Member since {{ since | date: 'MMMM y' }}</p>
      }
      <div class="badges">
        <app-role-badges [roles]="roles()" />
        <app-trust-badges [flags]="flags()">
          @if (!isEmailVerified()) {
            <app-badge icon="mail_outline">Email not verified</app-badge>
          }
        </app-trust-badges>
      </div>
    </div>
  `,
  styleUrl: './profile-header-card.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProfileHeaderCard {
  readonly fullName = input.required<string>();
  readonly companyName = input<string | null>(null);
  /** "Pune, Maharashtra". */
  readonly location = input<string | null>(null);
  readonly memberSince = input<string | null>(null);
  readonly roles = input.required<readonly UserRole[]>();
  readonly isEmailVerified = input(false);
  readonly isGstinVerified = input(false);
  readonly hasGstin = input(false);
  readonly isDocumentsVerified = input(false);

  /** The same badges others see on your listings and deals. */
  protected readonly flags = computed(() => ({
    isEmailVerified: this.isEmailVerified(),
    isGstinVerified: this.isGstinVerified(),
    hasGstin: this.hasGstin(),
    isDocumentsVerified: this.isDocumentsVerified(),
  }));
}
