import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { catchError, of } from 'rxjs';

import { AdminUserRow } from '../../core/admin/admin.models';
import { AdminService, QueryValues } from '../../core/admin/admin.service';
import { ReferenceDataService, State } from '../../core/reference/reference-data.service';
import { Badge, DataCell, DataColumn, DataTable, PageHeader } from '../../shared/ui';
import { AdminListBase } from './admin-list-base';

/** /admin/users: search by name, email or company; filter by role, state, verified and suspended. Filters live in the URL. */
@Component({
  selector: 'app-admin-users-page',
  imports: [DatePipe, FormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, MatSelectModule, Badge, DataCell, DataTable, PageHeader],
  template: `
    <div class="page">
      <app-page-header title="Users" subtitle="Everyone registered, with their roles and status." />

      <form class="filters" role="search" aria-label="Filter users" (submit)="search($event, q.value)">
        <mat-form-field class="wide" subscriptSizing="dynamic">
          <mat-label>Name, email or company</mat-label>
          <mat-icon matPrefix aria-hidden="true">search</mat-icon>
          <input #q matInput type="search" maxlength="100" [value]="filter('q')" />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Role</mat-label>
          <mat-select [value]="filter('role')" (selectionChange)="setFilters({ role: $event.value })">
            <mat-option value="">Any</mat-option>
            <mat-option value="Buyer">Buyer</mat-option>
            <mat-option value="Seller">Seller</mat-option>
            <mat-option value="Admin">Admin</mat-option>
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>State</mat-label>
          <mat-select [value]="filter('stateId')" (selectionChange)="setFilters({ stateId: $event.value })">
            <mat-option value="">Any</mat-option>
            @for (state of states(); track state.id) {
              <mat-option [value]="state.id">{{ state.name }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Email</mat-label>
          <mat-select [value]="filter('verified')" (selectionChange)="setFilters({ verified: $event.value })">
            <mat-option value="">Any</mat-option>
            <mat-option value="true">Verified</mat-option>
            <mat-option value="false">Not verified</mat-option>
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Account</mat-label>
          <mat-select [value]="filter('suspended')" (selectionChange)="setFilters({ suspended: $event.value })">
            <mat-option value="">Any</mat-option>
            <mat-option value="false">Active</mat-option>
            <mat-option value="true">Suspended</mat-option>
          </mat-select>
        </mat-form-field>
      </form>

      <div class="toolbar">
        <p class="muted" role="status">{{ status() === 'ready' ? totalCount() + (totalCount() === 1 ? ' user' : ' users') : '' }}</p>
        @if (hasFilters()) {
          <button mat-button type="button" (click)="clearFilters()">Clear filters</button>
        }
      </div>

      <app-data-table
        caption="Users"
        [columns]="columns"
        [rows]="rows()"
        [status]="status()"
        [error]="loadError()"
        [page]="page()"
        [pageSize]="pageSize"
        [totalCount]="totalCount()"
        emptyIcon="group"
        emptyTitle="No users found"
        (retry)="reload()"
        (pageChange)="setPage($event)"
      >
        <ng-template appCell="name" let-row>
          <a class="cell-title" [routerLink]="['/admin/users', row.id]">{{ row.fullName || '(no name)' }}</a>
          <div class="muted small">{{ row.email }}</div>
        </ng-template>
        <ng-template appCell="company" let-row>
          {{ row.companyName ?? '–' }}
          @if (row.cityName) {
            <div class="muted small">{{ row.cityName }}, {{ row.stateName }}</div>
          }
        </ng-template>
        <ng-template appCell="roles" let-row>
          <div class="badges">
            @for (role of row.roles; track role) {
              <app-badge [variant]="role === 'Admin' ? 'info' : 'primary'">{{ role }}</app-badge>
            }
          </div>
        </ng-template>
        <ng-template appCell="status" let-row>
          <div class="badges">
            @if (row.isSuspended) {
              <app-badge variant="warning" icon="block">Suspended</app-badge>
            } @else {
              <app-badge variant="success">Active</app-badge>
            }
            @if (!row.isEmailVerified) {
              <app-badge icon="mail_outline">Unverified</app-badge>
            }
          </div>
        </ng-template>
        <ng-template appCell="joined" let-row>{{ row.createdAt | date: 'd MMM y' }}</ng-template>
      </app-data-table>
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminUsersPage extends AdminListBase<AdminUserRow> {
  private readonly admin = inject(AdminService);

  protected readonly filterKeys = ['q', 'role', 'stateId', 'verified', 'suspended'] as const;
  protected readonly states = toSignal(inject(ReferenceDataService).getStates().pipe(catchError(() => of<State[]>([]))), { initialValue: [] });

  protected readonly columns: DataColumn<AdminUserRow>[] = [
    { key: 'name', label: 'Name', sortValue: (r) => r.fullName.toLowerCase() },
    { key: 'company', label: 'Company', sortValue: (r) => r.companyName?.toLowerCase() ?? null },
    { key: 'roles', label: 'Roles' },
    { key: 'status', label: 'Status', sortValue: (r) => (r.isSuspended ? 1 : 0) },
    { key: 'joined', label: 'Joined', sortValue: (r) => r.createdAt },
  ];

  protected fetch(values: QueryValues) {
    return this.admin.users(values);
  }

  protected search(event: Event, q: string): void {
    event.preventDefault();
    this.setFilters({ q });
  }
}
