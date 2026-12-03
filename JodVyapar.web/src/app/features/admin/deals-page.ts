import { DatePipe, DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { catchError, of } from 'rxjs';

import { AdminCategory, AdminDealRow } from '../../core/admin/admin.models';
import { AdminService, QueryValues } from '../../core/admin/admin.service';
import { formatMoney, formatUnitPrice } from '../../core/deals/deal-format';
import { errorMessage } from '../../core/forms/form-errors';
import { formatQuantity } from '../../core/listings/listing-format';
import { ReferenceDataService, State } from '../../core/reference/reference-data.service';
import { DataCell, DataColumn, DataTable, DealStatusChip, OutcomeChip, PageHeader } from '../../shared/ui';
import { AdminListBase } from './admin-list-base';
import { categoryOptions } from './products-page';

const FILTER_KEYS = ['status', 'outcome', 'from', 'to', 'dealNumber', 'party', 'categoryId', 'stateId'] as const;

/**
 * /admin/deals: every deal with both parties' identities. Filters (status, outcome, created between, deal number, party,
 * category, delivery state) live in the URL; "Export CSV" downloads the same filtered list (max 5,000 rows).
 */
@Component({
  selector: 'app-admin-deals-page',
  imports: [DatePipe, RouterLink, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, MatSelectModule, DataCell, DataTable, DealStatusChip, OutcomeChip, PageHeader],
  template: `
    <div class="page">
      <app-page-header title="Deals" subtitle="Every negotiation, with both parties' details." />

      <form class="filters" role="search" aria-label="Filter deals" (submit)="search($event, number.value, party.value)">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Deal number</mat-label>
          <input #number matInput maxlength="20" placeholder="JV-000123" [value]="filter('dealNumber')" />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Buyer or seller</mat-label>
          <input #party matInput maxlength="100" placeholder="Name, company or email" [value]="filter('party')" />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Status</mat-label>
          <mat-select [value]="filter('status')" (selectionChange)="setFilters({ status: $event.value })">
            <mat-option value="">Any</mat-option>
            @for (s of statuses; track s) {
              <mat-option [value]="s">{{ s }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Outcome (finalized deals)</mat-label>
          <mat-select [value]="filter('outcome')" (selectionChange)="setFilters({ outcome: $event.value })">
            <mat-option value="">Any</mat-option>
            <mat-option value="None">Awaiting outcome</mat-option>
            <mat-option value="Completed">Completed</mat-option>
            <mat-option value="FellThrough">Fell through</mat-option>
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Category</mat-label>
          <mat-select [value]="filter('categoryId')" (selectionChange)="setFilters({ categoryId: $event.value })">
            <mat-option value="">Any</mat-option>
            @for (option of categories(); track option.id) {
              <mat-option [value]="option.id">{{ option.label }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Delivery state</mat-label>
          <mat-select [value]="filter('stateId')" (selectionChange)="setFilters({ stateId: $event.value })">
            <mat-option value="">Any</mat-option>
            @for (state of states(); track state.id) {
              <mat-option [value]="state.id">{{ state.name }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Created from</mat-label>
          <input matInput type="date" [value]="filter('from')" (change)="setFilters({ from: $any($event.target).value })" />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Created to</mat-label>
          <input matInput type="date" [value]="filter('to')" (change)="setFilters({ to: $any($event.target).value })" />
        </mat-form-field>
        <div class="actions">
          <button mat-flat-button type="submit">Search</button>
        </div>
      </form>

      <div class="toolbar">
        <p class="muted" role="status">{{ status() === 'ready' ? totalCount() + (totalCount() === 1 ? ' deal' : ' deals') : '' }}</p>
        <div class="actions">
          @if (hasFilters()) {
            <button mat-button type="button" (click)="clearFilters()">Clear filters</button>
          }
          <button mat-stroked-button type="button" [disabled]="exporting()" (click)="export()">
            <mat-icon aria-hidden="true">download</mat-icon>
            {{ exporting() ? 'Exporting…' : 'Export CSV' }}
          </button>
        </div>
      </div>

      <app-data-table
        caption="Deals"
        [columns]="columns"
        [rows]="rows()"
        [status]="status()"
        [error]="loadError()"
        [page]="page()"
        [pageSize]="pageSize"
        [totalCount]="totalCount()"
        emptyIcon="handshake"
        emptyTitle="No deals found"
        (retry)="reload()"
        (pageChange)="setPage($event)"
      >
        <ng-template appCell="deal" let-row>
          <a class="cell-title" [routerLink]="['/admin/deals', row.id]">{{ row.dealNumber }}</a>
          <div class="muted small">{{ row.product.title }}</div>
        </ng-template>
        <ng-template appCell="buyer" let-row>
          <a [routerLink]="['/admin/users', row.buyer.userId]">{{ row.buyer.companyName || row.buyer.fullName }}</a>
          <div class="muted small">{{ row.deliveryCityName }}, {{ row.deliveryStateName }}</div>
        </ng-template>
        <ng-template appCell="seller" let-row>
          <a [routerLink]="['/admin/users', row.seller.userId]">{{ row.seller.companyName || row.seller.fullName }}</a>
        </ng-template>
        <ng-template appCell="terms" let-row>
          {{ terms(row) }}
          @if ((row.agreed ?? row.currentTerms).total !== null) {
            <div class="muted small">{{ money((row.agreed ?? row.currentTerms).total) }}</div>
          }
        </ng-template>
        <ng-template appCell="status" let-row>
          <div class="badges">
            <app-deal-status-chip [status]="row.status" />
            @if (row.status === 'Finalized') {
              <app-outcome-chip [outcome]="row.outcome" />
            }
          </div>
        </ng-template>
        <ng-template appCell="created" let-row>{{ row.createdAt | date: 'd MMM y' }}</ng-template>
      </app-data-table>
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminDealsPage extends AdminListBase<AdminDealRow> {
  private readonly admin = inject(AdminService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly document = inject(DOCUMENT);

  protected readonly filterKeys = FILTER_KEYS;
  protected readonly statuses = ['Open', 'Finalized', 'Declined', 'Cancelled', 'Expired'];
  protected readonly states = toSignal(inject(ReferenceDataService).getStates().pipe(catchError(() => of<State[]>([]))), { initialValue: [] });
  private readonly tree = toSignal(this.admin.categories().pipe(catchError(() => of<AdminCategory[]>([]))), { initialValue: [] });
  protected readonly categories = computed(() => categoryOptions(this.tree()));
  protected readonly exporting = signal(false);
  protected readonly money = formatMoney;

  protected readonly columns: DataColumn<AdminDealRow>[] = [
    { key: 'deal', label: 'Deal', sortValue: (r) => r.dealNumber },
    { key: 'buyer', label: 'Buyer', sortValue: (r) => (r.buyer.companyName || r.buyer.fullName).toLowerCase() },
    { key: 'seller', label: 'Seller', sortValue: (r) => (r.seller.companyName || r.seller.fullName).toLowerCase() },
    { key: 'terms', label: 'Terms (agreed or latest)', sortValue: (r) => (r.agreed ?? r.currentTerms).total },
    { key: 'status', label: 'Status', sortValue: (r) => r.status },
    { key: 'created', label: 'Created', sortValue: (r) => r.createdAt },
  ];

  protected fetch(values: QueryValues) {
    return this.admin.deals(values);
  }

  protected search(event: Event, dealNumber: string, party: string): void {
    event.preventDefault();
    this.setFilters({ dealNumber, party });
  }

  protected terms(row: AdminDealRow): string {
    const t = row.agreed ?? row.currentTerms;
    return `${formatQuantity(t.quantity, row.product.unitSymbol)} × ${formatUnitPrice(t.pricePerUnit, row.product.unitSymbol)}`;
  }

  /** Downloads the filtered list as CSV (the API applies the filters and the 5,000-row cap, and logs the export). */
  protected export(): void {
    const values: QueryValues = Object.fromEntries(FILTER_KEYS.map((key) => [key, this.filter(key)]));
    this.exporting.set(true);
    this.admin.exportDeals(values).subscribe({
      next: (blob) => {
        this.exporting.set(false);
        const url = URL.createObjectURL(blob);
        const link = this.document.createElement('a');
        link.href = url;
        link.download = `jodvyapar-deals-${new Date().toISOString().slice(0, 10)}.csv`;
        link.click();
        URL.revokeObjectURL(url);
        this.snackBar.open('Export downloaded (up to 5,000 deals).', 'OK', { duration: 4000 });
      },
      error: (err: unknown) => {
        this.exporting.set(false);
        this.snackBar.open(errorMessage(err), 'OK', { duration: 6000 });
      },
    });
  }
}
