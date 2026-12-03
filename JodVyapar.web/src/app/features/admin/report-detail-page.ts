import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { RouterLink } from '@angular/router';
import { Observable, switchMap } from 'rxjs';

import { AdminReportDetail, PersonRef, REPORT_REASON_LABELS } from '../../core/admin/admin.models';
import { AdminService } from '../../core/admin/admin.service';
import { AlertBanner, Badge, EmptyState, PrimaryButton, Skeleton, askReason } from '../../shared/ui';
import { ListingDetailBase } from '../search/listing-detail-base';
import { AdminActionRunner } from './admin-actions';

/**
 * /admin/reports/:id: the report, what it's about (with links), and the actions: open the target, hide the
 * product, suspend a party, and resolve (Dismissed or Action taken, with a note). Resolving never acts by itself.
 */
@Component({
  selector: 'app-admin-report-page',
  imports: [DatePipe, ReactiveFormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, MatRadioModule, AlertBanner, Badge, EmptyState, PrimaryButton, Skeleton],
  template: `
    <div class="page">
      <a class="back" routerLink="/admin/reports"><mat-icon aria-hidden="true">arrow_back</mat-icon>Reports</a>
      @switch (status()) {
        @case ('loading') {
          <div aria-busy="true"><span class="jv-sr-only" role="status">Loading report…</span><app-skeleton shape="block" /></div>
        }
        @case ('not-found') {
          <app-empty-state icon="flag" title="Report not found" message="This report doesn't exist." [headingLevel]="1" />
        }
        @case ('error') {
          <h1 class="jv-sr-only">Report</h1>
          <app-alert-banner type="error" title="Couldn't load this report">
            <p>{{ loadError() }}</p>
            <button mat-button type="button" class="jv-banner-action" (click)="reload()">Retry</button>
          </app-alert-banner>
        }
        @case ('ready') {
          @if (detail(); as r) {
            <header class="panel">
              <div class="toolbar">
                <h1>{{ reasonLabel(r.reason) }}</h1>
                <app-badge [variant]="r.status === 'Open' ? 'warning' : r.status === 'ActionTaken' ? 'success' : 'neutral'">
                  {{ r.status === 'ActionTaken' ? 'Action taken' : r.status }}
                </app-badge>
              </div>
              <dl class="details">
                <dt>Reported by</dt><dd><a [routerLink]="['/admin/users', r.reporter.id]">{{ name(r.reporter) }}</a></dd>
                <dt>When</dt><dd>{{ r.createdAt | date: 'd MMM y, h:mm a' }}</dd>
                <dt>Details</dt><dd>{{ r.details ?? '–' }}</dd>
                @if (r.otherOpenReportsOnTarget) {
                  <dt>Other open reports</dt><dd>{{ r.otherOpenReportsOnTarget }} on the same {{ r.target.targetType.toLowerCase() }}</dd>
                }
              </dl>
              @if (r.status !== 'Open') {
                <app-alert-banner type="info" title="Resolved">
                  <p>{{ r.resolvedAt | date: 'd MMM y, h:mm a' }}{{ r.resolvedByName ? ' by ' + r.resolvedByName : '' }}{{ r.resolutionNote ? ': ' + r.resolutionNote : '' }}</p>
                </app-alert-banner>
              }
            </header>

            <section class="panel" aria-labelledby="target-heading">
              <h2 id="target-heading">About this {{ r.target.targetType.toLowerCase() }}</h2>
              @if (r.target.exists) {
                <dl class="details">
                  <dt>{{ r.target.targetType }}</dt>
                  <dd>
                    <a [routerLink]="[r.target.targetType === 'Product' ? '/admin/products' : '/admin/deals', r.target.targetId]">{{ r.target.label }}</a>
                  </dd>
                  <dt>Status</dt><dd>{{ r.target.status }}</dd>
                  @if (r.target.seller; as seller) {
                    <dt>Seller</dt><dd><a [routerLink]="['/admin/users', seller.id]">{{ name(seller) }}</a></dd>
                  }
                  @if (r.target.buyer; as buyer) {
                    <dt>Buyer</dt><dd><a [routerLink]="['/admin/users', buyer.id]">{{ name(buyer) }}</a></dd>
                  }
                </dl>
                <div class="actions">
                  @if (r.target.targetType === 'Product' && !r.target.isHidden) {
                    <button mat-stroked-button type="button" class="danger" [disabled]="busy()" (click)="hide(r)">
                      <mat-icon aria-hidden="true">visibility_off</mat-icon>Hide product
                    </button>
                  }
                  @if (r.target.seller; as seller) {
                    <button mat-stroked-button type="button" class="danger" [disabled]="busy()" (click)="suspend(seller, 'seller')">
                      <mat-icon aria-hidden="true">block</mat-icon>Suspend seller
                    </button>
                  }
                  @if (r.target.buyer; as buyer) {
                    <button mat-stroked-button type="button" class="danger" [disabled]="busy()" (click)="suspend(buyer, 'buyer')">
                      <mat-icon aria-hidden="true">block</mat-icon>Suspend buyer
                    </button>
                  }
                </div>
              } @else {
                <p class="muted">This {{ r.target.targetType.toLowerCase() }} no longer exists.</p>
              }
            </section>

            @if (r.status === 'Open') {
              <section class="panel" aria-labelledby="resolve-heading">
                <h2 id="resolve-heading">Resolve</h2>
                <p class="muted small">Resolving only records the outcome. Hide or suspend above first if action is needed.</p>
                <form class="resolve" (submit)="resolve($event, r)" novalidate>
                  <mat-radio-group [formControl]="outcome" aria-label="Outcome">
                    <mat-radio-button value="ActionTaken">Action taken</mat-radio-button>
                    <mat-radio-button value="Dismissed">Dismiss (no action needed)</mat-radio-button>
                  </mat-radio-group>
                  <mat-form-field>
                    <mat-label>Note (optional)</mat-label>
                    <textarea matInput rows="2" maxlength="500" [formControl]="note"></textarea>
                  </mat-form-field>
                  <div>
                    <app-primary-button type="submit" label="Resolve report" loadingLabel="Resolving…" [loading]="busy()" />
                  </div>
                </form>
              </section>
            }
          }
        }
      }
    </div>
  `,
  styles: `
    .resolve {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);

      mat-radio-group {
        display: flex;
        flex-wrap: wrap;
        gap: var(--jv-space-3);
      }

      mat-form-field {
        width: 100%;
      }
    }
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminReportPage extends ListingDetailBase<AdminReportDetail> {
  private readonly admin = inject(AdminService);
  private readonly dialog = inject(MatDialog);
  private readonly actions = inject(AdminActionRunner);

  protected readonly busy = signal(false);
  protected readonly outcome = new FormControl<'ActionTaken' | 'Dismissed'>('ActionTaken', { nonNullable: true, validators: [Validators.required] });
  protected readonly note = new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500)] });

  protected fetch(id: string): Observable<AdminReportDetail> {
    return this.admin.report(id);
  }

  protected pageTitle(): string {
    return 'Report | Admin';
  }

  protected reasonLabel(reason: string): string {
    return REPORT_REASON_LABELS[reason] ?? reason;
  }

  protected name(person: PersonRef): string {
    return person.companyName ? `${person.fullName} (${person.companyName})` : person.fullName || '(unknown)';
  }

  protected resolve(event: Event, report: AdminReportDetail): void {
    event.preventDefault();
    this.busy.set(true);
    this.actions.run(
      this.admin.resolveReport(report.id, this.outcome.value, this.note.value.trim() || null),
      'Report resolved.',
      (r) => this.detail.set(r),
      () => this.busy.set(false),
    );
  }

  protected hide(report: AdminReportDetail): void {
    askReason(this.dialog, {
      title: 'Hide this product?',
      message: 'Buyers stop seeing it and no new quote requests can start. The seller sees the reason.',
      confirmLabel: 'Hide product',
      destructive: true,
    }).subscribe((reason) => {
      this.busy.set(true);
      this.actions.run(
        this.admin.hideProduct(report.target.targetId, reason).pipe(switchMap(() => this.admin.report(report.id))),
        'Product hidden.',
        (r) => this.detail.set(r),
        () => this.busy.set(false),
      );
    });
  }

  protected suspend(person: PersonRef, role: 'buyer' | 'seller'): void {
    askReason(this.dialog, {
      title: `Suspend the ${role}?`,
      message: `${this.name(person)} can't sign in until reactivated, their products leave search and their open deals are cancelled.`,
      confirmLabel: 'Suspend',
      destructive: true,
    }).subscribe((reason) => {
      this.busy.set(true);
      this.actions.run(
        this.admin.suspendUser(person.id, reason).pipe(switchMap(() => this.admin.report(this.id()))),
        'User suspended.',
        (r) => this.detail.set(r),
        () => this.busy.set(false),
      );
    });
  }
}
