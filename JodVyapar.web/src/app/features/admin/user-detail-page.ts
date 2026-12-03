import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Observable, filter } from 'rxjs';

import { AdminUserDetail, REPORT_REASON_LABELS } from '../../core/admin/admin.models';
import { AdminService } from '../../core/admin/admin.service';
import { AlertBanner, Badge, EmptyState, PrimaryButton, Skeleton, askReason, confirm } from '../../shared/ui';
import { ListingDetailBase } from '../search/listing-detail-base';
import { AdminActionRunner } from './admin-actions';

/**
 * /admin/users/:id: full details (contact, company, roles, status), counts, activity and reports about the user,
 * with Suspend (reason required; cancels their open deals) and Reactivate. Admins can't be suspended.
 */
@Component({
  selector: 'app-admin-user-page',
  imports: [DatePipe, RouterLink, MatButtonModule, MatIcon, AlertBanner, Badge, EmptyState, PrimaryButton, Skeleton],
  template: `
    <div class="page">
      <a class="back" routerLink="/admin/users"><mat-icon aria-hidden="true">arrow_back</mat-icon>Users</a>
      @switch (status()) {
        @case ('loading') {
          <div aria-busy="true"><span class="jv-sr-only" role="status">Loading user…</span><app-skeleton shape="block" /><app-skeleton shape="block" /></div>
        }
        @case ('not-found') {
          <app-empty-state icon="person_off" title="User not found" message="This user doesn't exist." [headingLevel]="1" />
        }
        @case ('error') {
          <h1 class="jv-sr-only">User</h1>
          <app-alert-banner type="error" title="Couldn't load this user">
            <p>{{ loadError() }}</p>
            <button mat-button type="button" class="jv-banner-action" (click)="reload()">Retry</button>
          </app-alert-banner>
        }
        @case ('ready') {
          @if (detail(); as u) {
            <header class="panel">
              <div class="toolbar">
                <div>
                  <h1>{{ u.fullName || '(no name)' }}</h1>
                  <p class="muted">{{ u.companyName ?? 'No company details' }}</p>
                </div>
                <div class="actions">
                  @if (u.isSuspended) {
                    <app-primary-button label="Reactivate" loadingLabel="Reactivating…" [loading]="busy()" (click)="reactivate(u)" />
                  } @else if (!isAdmin()) {
                    <button mat-stroked-button type="button" class="danger" [disabled]="busy()" (click)="suspend(u)">
                      <mat-icon aria-hidden="true">block</mat-icon>Suspend
                    </button>
                  }
                </div>
              </div>
              <div class="badges">
                @for (role of u.roles; track role) {
                  <app-badge [variant]="role === 'Admin' ? 'info' : 'primary'">{{ role }}</app-badge>
                }
                @if (u.isSuspended) {
                  <app-badge variant="warning" icon="block">Suspended</app-badge>
                }
                <app-badge [variant]="u.isEmailVerified ? 'success' : 'neutral'" [icon]="u.isEmailVerified ? 'verified' : 'mail_outline'">
                  {{ u.isEmailVerified ? 'Email verified' : 'Email not verified' }}
                </app-badge>
                @if (u.isGstinVerified) {
                  <app-badge variant="success" icon="verified">GSTIN verified</app-badge>
                }
              </div>
              @if (u.isSuspended) {
                <app-alert-banner type="warning" title="Suspended">
                  <p>{{ u.suspendedAt | date: 'd MMM y, h:mm a' }}: {{ u.suspendedReason }}</p>
                </app-alert-banner>
              }
              @if (isAdmin()) {
                <p class="muted small">Admin accounts can't be suspended here.</p>
              }
            </header>

            <div class="grid-2">
              <section class="panel" aria-labelledby="contact-heading">
                <h2 id="contact-heading">Details</h2>
                <dl class="details">
                  <dt>Email</dt><dd><a [href]="'mailto:' + u.email">{{ u.email }}</a></dd>
                  <dt>Mobile</dt><dd>{{ u.mobile ? '+91 ' + u.mobile : '–' }}</dd>
                  <dt>GSTIN</dt><dd>{{ u.gstin ?? '–' }}</dd>
                  <dt>Location</dt><dd>{{ u.cityName ? u.cityName + ', ' + u.stateName : '–' }}</dd>
                  <dt>Joined</dt><dd>{{ u.createdAt | date: 'd MMM y, h:mm a' }}</dd>
                  <dt>About</dt><dd>{{ u.about ?? '–' }}</dd>
                </dl>
              </section>

              <section class="panel" aria-labelledby="activity-heading">
                <h2 id="activity-heading">Activity</h2>
                <dl class="details">
                  <dt>Products</dt>
                  <dd>
                    <a [routerLink]="['/admin/products']" [queryParams]="{ sellerId: u.id }">{{ u.counts.products }}</a>
                    ({{ u.counts.activeProducts }} active, {{ u.counts.hiddenProducts }} hidden)
                  </dd>
                  <dt>Deals</dt>
                  <dd>
                    <a [routerLink]="['/admin/deals']" [queryParams]="{ party: u.email }">{{ u.counts.dealsAsBuyer + u.counts.dealsAsSeller }}</a>
                    ({{ u.counts.dealsAsBuyer }} as buyer, {{ u.counts.dealsAsSeller }} as seller; {{ u.counts.openDeals }} open, {{ u.counts.finalizedDeals }} finalized)
                  </dd>
                  <dt>Searches</dt><dd>{{ u.counts.searches }}</dd>
                  <dt>Quote requests</dt><dd>{{ u.counts.quoteRequests }}</dd>
                  <dt>Last activity</dt><dd>{{ u.counts.lastActivityAt ? (u.counts.lastActivityAt | date: 'd MMM y, h:mm a') : '–' }}</dd>
                </dl>
              </section>
            </div>

            <section class="panel" aria-labelledby="reports-heading">
              <h2 id="reports-heading">Reports about their products and deals</h2>
              @if (u.reports.length) {
                <ul class="list">
                  @for (r of u.reports; track r.id) {
                    <li>
                      <a [routerLink]="['/admin/reports', r.id]">{{ reasonLabel(r.reason) }}</a>
                      <span class="muted small">{{ r.targetType }} · {{ r.createdAt | date: 'd MMM y' }}</span>
                      <app-badge [variant]="r.status === 'Open' ? 'warning' : 'neutral'">{{ r.status === 'ActionTaken' ? 'Action taken' : r.status }}</app-badge>
                    </li>
                  }
                </ul>
              } @else {
                <p class="muted">No reports.</p>
              }
            </section>
          }
        }
      }
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminUserPage extends ListingDetailBase<AdminUserDetail> {
  private readonly admin = inject(AdminService);
  private readonly dialog = inject(MatDialog);
  private readonly actions = inject(AdminActionRunner);

  protected readonly busy = signal(false);
  protected readonly isAdmin = computed(() => this.detail()?.roles.includes('Admin') ?? false);

  protected fetch(id: string): Observable<AdminUserDetail> {
    return this.admin.user(id);
  }

  protected pageTitle(user: AdminUserDetail): string {
    return `${user.fullName} | Admin`;
  }

  protected reasonLabel(reason: string): string {
    return REPORT_REASON_LABELS[reason] ?? reason;
  }

  protected suspend(user: AdminUserDetail): void {
    askReason(this.dialog, {
      title: `Suspend ${user.fullName}?`,
      message: "They can't sign in until reactivated, their products leave search, and their open deals are cancelled (the other party is told, without names).",
      confirmLabel: 'Suspend',
      destructive: true,
    }).subscribe((reason) => {
      this.busy.set(true);
      this.actions.run(this.admin.suspendUser(user.id, reason), 'User suspended.', (u) => this.detail.set(u), () => this.busy.set(false));
    });
  }

  protected reactivate(user: AdminUserDetail): void {
    confirm(this.dialog, {
      title: `Reactivate ${user.fullName}?`,
      message: 'They can sign in again and their products return to search. Cancelled deals stay cancelled.',
      confirmLabel: 'Reactivate',
    })
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.busy.set(true);
        this.actions.run(this.admin.reactivateUser(user.id), 'User reactivated.', (u) => this.detail.set(u), () => this.busy.set(false));
      });
  }
}
