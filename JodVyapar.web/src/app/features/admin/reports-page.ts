import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';

import { AdminReportRow, REPORT_REASON_LABELS } from '../../core/admin/admin.models';
import { AdminService, QueryValues } from '../../core/admin/admin.service';
import { Badge, DataCell, DataColumn, DataTable, PageHeader } from '../../shared/ui';
import { AdminListBase } from './admin-list-base';

/** /admin/reports: the report queue, Open first by default, filtered by status and target type (in the URL). */
@Component({
  selector: 'app-admin-reports-page',
  imports: [DatePipe, RouterLink, MatButtonModule, MatButtonToggleModule, MatFormFieldModule, MatSelectModule, Badge, DataCell, DataTable, PageHeader],
  template: `
    <div class="page">
      <app-page-header title="Reports" subtitle="What users have flagged. Resolving records the outcome; hide or suspend from the report." />

      <div class="toolbar">
        <mat-button-toggle-group aria-label="Report status" [value]="statusFilter()" (change)="setStatus($event.value)" hideSingleSelectionIndicator>
          <mat-button-toggle value="Open">Open</mat-button-toggle>
          <mat-button-toggle value="ActionTaken">Action taken</mat-button-toggle>
          <mat-button-toggle value="Dismissed">Dismissed</mat-button-toggle>
          <mat-button-toggle value="all">All</mat-button-toggle>
        </mat-button-toggle-group>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>About</mat-label>
          <mat-select [value]="filter('targetType')" (selectionChange)="setFilters({ targetType: $event.value })">
            <mat-option value="">Products and deals</mat-option>
            <mat-option value="Product">Products</mat-option>
            <mat-option value="Deal">Deals</mat-option>
          </mat-select>
        </mat-form-field>
      </div>

      <p class="muted" role="status">{{ status() === 'ready' ? totalCount() + (totalCount() === 1 ? ' report' : ' reports') : '' }}</p>

      <app-data-table
        caption="Reports"
        [columns]="columns"
        [rows]="rows()"
        [status]="status()"
        [error]="loadError()"
        [page]="page()"
        [pageSize]="pageSize"
        [totalCount]="totalCount()"
        emptyIcon="flag"
        emptyTitle="No reports here"
        emptyMessage="Nothing to review with these filters."
        (retry)="reload()"
        (pageChange)="setPage($event)"
      >
        <ng-template appCell="reason" let-row>
          <a class="cell-title" [routerLink]="['/admin/reports', row.id]">{{ reasonLabel(row.reason) }}</a>
          @if (row.details) {
            <div class="muted small">{{ row.details }}</div>
          }
        </ng-template>
        <ng-template appCell="target" let-row>
          {{ row.targetLabel }}
          <div class="muted small">{{ row.targetType }}</div>
        </ng-template>
        <ng-template appCell="reporter" let-row>
          <a [routerLink]="['/admin/users', row.reporter.id]">{{ row.reporter.companyName ?? row.reporter.fullName }}</a>
        </ng-template>
        <ng-template appCell="status" let-row>
          <app-badge [variant]="row.status === 'Open' ? 'warning' : row.status === 'ActionTaken' ? 'success' : 'neutral'">
            {{ row.status === 'ActionTaken' ? 'Action taken' : row.status }}
          </app-badge>
        </ng-template>
        <ng-template appCell="created" let-row>{{ row.createdAt | date: 'd MMM y, h:mm a' }}</ng-template>
      </app-data-table>
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminReportsPage extends AdminListBase<AdminReportRow> {
  private readonly admin = inject(AdminService);

  protected readonly filterKeys = ['status', 'targetType'] as const;

  protected readonly columns: DataColumn<AdminReportRow>[] = [
    { key: 'reason', label: 'Reason', sortValue: (r) => r.reason },
    { key: 'target', label: 'About', sortValue: (r) => r.targetLabel.toLowerCase() },
    { key: 'reporter', label: 'Reported by' },
    { key: 'status', label: 'Status', sortValue: (r) => r.status },
    { key: 'created', label: 'Reported', sortValue: (r) => r.createdAt },
  ];

  /** "Open" unless the URL says otherwise ("all" = no status filter). */
  protected statusFilter(): string {
    return this.filter('status') || 'Open';
  }

  protected fetch(values: QueryValues) {
    const status = (values['status'] as string | null) || 'Open';
    return this.admin.reports({ ...values, status: status === 'all' ? null : status });
  }

  protected setStatus(status: string): void {
    this.setFilters({ status: status === 'Open' ? null : status });
  }

  protected reasonLabel(reason: string): string {
    return REPORT_REASON_LABELS[reason] ?? reason;
  }
}
