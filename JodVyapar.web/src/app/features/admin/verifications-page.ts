import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { RouterLink } from '@angular/router';

import { AdminVerificationRow } from '../../core/admin/admin.models';
import { AdminService, QueryValues } from '../../core/admin/admin.service';
import { BUSINESS_TYPES } from '../../core/profile/profile.models';
import { DataCell, DataColumn, DataTable, PageHeader, VerificationStatusChip } from '../../shared/ui';
import { AdminListBase } from './admin-list-base';

/** "Farmer or FPO" for a business type key; a dash when not given. */
export function businessTypeLabel(type: string | null): string {
  return type ? (BUSINESS_TYPES.find((t) => t.value === type)?.label ?? type) : '–';
}

/**
 * /admin/verifications: users by document verification status. Pending (the default) is the review queue, oldest
 * upload first; Approved and Rejected show the latest first. The status lives in the URL.
 */
@Component({
  selector: 'app-admin-verifications-page',
  imports: [DatePipe, RouterLink, MatButtonToggleModule, DataCell, DataTable, PageHeader, VerificationStatusChip],
  template: `
    <div class="page">
      <app-page-header
        title="Verifications"
        subtitle="Business documents from users without a GSTIN. Approving shows “Documents verified” on their listings and deals."
      />

      <div class="toolbar">
        <mat-button-toggle-group aria-label="Verification status" [value]="statusFilter()" (change)="setStatus($event.value)" hideSingleSelectionIndicator>
          <mat-button-toggle value="Pending">Pending</mat-button-toggle>
          <mat-button-toggle value="Approved">Approved</mat-button-toggle>
          <mat-button-toggle value="Rejected">Rejected</mat-button-toggle>
        </mat-button-toggle-group>
      </div>

      <p class="muted" role="status">{{ status() === 'ready' ? totalCount() + (totalCount() === 1 ? ' user' : ' users') : '' }}</p>

      <app-data-table
        caption="Verifications"
        [columns]="columns"
        [rows]="rows()"
        [status]="status()"
        [error]="loadError()"
        [page]="page()"
        [pageSize]="pageSize"
        [totalCount]="totalCount()"
        emptyIcon="verified_user"
        [emptyTitle]="statusFilter() === 'Pending' ? 'Nothing to review' : 'No users here'"
        [emptyMessage]="statusFilter() === 'Pending' ? 'New uploads will appear here.' : 'No users with this status yet.'"
        (retry)="reload()"
        (pageChange)="setPage($event)"
      >
        <ng-template appCell="user" let-row>
          <a class="cell-title" [routerLink]="['/admin/verifications', row.userId]">{{ row.companyName }}</a>
          <div class="muted small">{{ row.fullName }} · {{ row.email }}</div>
        </ng-template>
        <ng-template appCell="type" let-row>{{ typeLabel(row.businessType) }}</ng-template>
        <ng-template appCell="location" let-row>{{ row.cityName }}, {{ row.stateName }}</ng-template>
        <ng-template appCell="documents" let-row>{{ row.documentCount }}</ng-template>
        <ng-template appCell="uploaded" let-row>{{ row.lastUploadedAt ? (row.lastUploadedAt | date: 'd MMM y, h:mm a') : '–' }}</ng-template>
        <ng-template appCell="status" let-row><app-verification-status-chip [status]="row.status" /></ng-template>
      </app-data-table>
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminVerificationsPage extends AdminListBase<AdminVerificationRow> {
  private readonly admin = inject(AdminService);

  protected readonly filterKeys = ['status'] as const;

  protected readonly columns: DataColumn<AdminVerificationRow>[] = [
    { key: 'user', label: 'Business', sortValue: (r) => r.companyName.toLowerCase() },
    { key: 'type', label: 'Type', sortValue: (r) => r.businessType ?? '', hideOnCard: true },
    { key: 'location', label: 'Location', sortValue: (r) => `${r.stateName} ${r.cityName}` },
    { key: 'documents', label: 'Documents', sortValue: (r) => r.documentCount },
    { key: 'uploaded', label: 'Last upload', sortValue: (r) => r.lastUploadedAt ?? '' },
    { key: 'status', label: 'Status', hideOnCard: true },
  ];

  /** "Pending" unless the URL says otherwise. */
  protected statusFilter(): string {
    return this.filter('status') || 'Pending';
  }

  protected fetch(values: QueryValues) {
    return this.admin.verifications({ ...values, status: (values['status'] as string | null) || 'Pending' });
  }

  protected setStatus(status: string): void {
    this.setFilters({ status: status === 'Pending' ? null : status });
  }

  protected typeLabel(type: string | null): string {
    return businessTypeLabel(type);
  }
}
