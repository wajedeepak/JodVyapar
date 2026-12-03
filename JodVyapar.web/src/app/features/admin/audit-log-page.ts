import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';

import { AuditLogEntry } from '../../core/admin/admin.models';
import { AdminService, QueryValues } from '../../core/admin/admin.service';
import { DataCell, DataColumn, DataTable, PageHeader } from '../../shared/ui';
import { AdminListBase } from './admin-list-base';

const ACTION_LABELS: Record<string, string> = {
  SuspendUser: 'Suspended user',
  ReactivateUser: 'Reactivated user',
  HideProduct: 'Hid product',
  RestoreProduct: 'Restored product',
  ResolveReport: 'Resolved report',
  CreateCategory: 'Added category',
  UpdateCategory: 'Renamed category',
  ActivateCategory: 'Activated category',
  DeactivateCategory: 'Deactivated category',
  ReorderCategories: 'Reordered categories',
  ExportDeals: 'Exported deals (CSV)',
};

const TARGET_LINKS: Record<string, string> = {
  User: '/admin/users',
  Product: '/admin/products',
  Deal: '/admin/deals',
  Report: '/admin/reports',
};

/** /admin/audit-log: every admin action, newest first, read-only. Filter by target type (and admin, from a link). */
@Component({
  selector: 'app-admin-audit-log-page',
  imports: [DatePipe, RouterLink, MatButtonModule, MatFormFieldModule, MatSelectModule, DataCell, DataTable, PageHeader],
  template: `
    <div class="page">
      <app-page-header title="Audit log" subtitle="Every admin action, newest first. Read-only." />

      <div class="toolbar">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>About</mat-label>
          <mat-select [value]="filter('targetType')" (selectionChange)="setFilters({ targetType: $event.value })">
            <mat-option value="">Everything</mat-option>
            <mat-option value="User">Users</mat-option>
            <mat-option value="Product">Products</mat-option>
            <mat-option value="Deal">Deals</mat-option>
            <mat-option value="Report">Reports</mat-option>
            <mat-option value="Category">Categories</mat-option>
          </mat-select>
        </mat-form-field>
        @if (hasFilters()) {
          <button mat-button type="button" (click)="clearFilters()">Clear filters</button>
        }
      </div>

      <app-data-table
        caption="Audit log"
        [columns]="columns"
        [rows]="rows()"
        [status]="status()"
        [error]="loadError()"
        [page]="page()"
        [pageSize]="pageSize"
        [totalCount]="totalCount()"
        emptyIcon="history"
        emptyTitle="No admin actions yet"
        (retry)="reload()"
        (pageChange)="setPage($event)"
      >
        <ng-template appCell="when" let-row>{{ row.createdAt | date: 'd MMM y, h:mm a' }}</ng-template>
        <ng-template appCell="admin" let-row>
          <a [routerLink]="[]" [queryParams]="{ adminId: row.adminUserId, page: null }" queryParamsHandling="merge">{{ row.adminName || 'Admin' }}</a>
        </ng-template>
        <ng-template appCell="action" let-row>
          {{ actionLabel(row.action) }}
          @if (row.targetId && targetLink(row.targetType)) {
            <a class="small" [routerLink]="[targetLink(row.targetType), row.targetId]">open</a>
          }
        </ng-template>
        <ng-template appCell="details" let-row><span class="muted">{{ row.details ?? '–' }}</span></ng-template>
      </app-data-table>
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminAuditLogPage extends AdminListBase<AuditLogEntry> {
  private readonly admin = inject(AdminService);

  protected readonly filterKeys = ['targetType', 'adminId'] as const;

  protected readonly columns: DataColumn<AuditLogEntry>[] = [
    { key: 'when', label: 'When', sortValue: (r) => r.createdAt },
    { key: 'admin', label: 'Admin', sortValue: (r) => r.adminName.toLowerCase() },
    { key: 'action', label: 'Action', sortValue: (r) => r.action },
    { key: 'details', label: 'Details' },
  ];

  protected fetch(values: QueryValues) {
    return this.admin.auditLog(values);
  }

  protected actionLabel(action: string): string {
    return ACTION_LABELS[action] ?? action;
  }

  protected targetLink(type: string): string | null {
    return TARGET_LINKS[type] ?? null;
  }
}
