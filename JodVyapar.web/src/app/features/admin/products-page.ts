import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { catchError, of } from 'rxjs';

import { AdminCategory, AdminProductRow } from '../../core/admin/admin.models';
import { AdminService, QueryValues } from '../../core/admin/admin.service';
import { formatMoneyRange, formatQuantity } from '../../core/listings/listing-format';
import { ReferenceDataService, State } from '../../core/reference/reference-data.service';
import { Badge, DataCell, DataColumn, DataTable, PageHeader } from '../../shared/ui';
import { AdminListBase } from './admin-list-base';

/** Every category, parents first then their subcategories (indented), including inactive ones, for filters. */
export function categoryOptions(tree: AdminCategory[]): { id: string; label: string }[] {
  return tree.flatMap((parent) => [
    { id: parent.id, label: parent.name + (parent.isActive ? '' : ' (inactive)') },
    ...parent.children.map((c) => ({ id: c.id, label: `— ${c.name}${c.isActive ? '' : ' (inactive)'}` })),
  ]);
}

/** /admin/products: search by title or seller; filter by category, state, status (Active, Paused, Hidden) and seller. */
@Component({
  selector: 'app-admin-products-page',
  imports: [DatePipe, RouterLink, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, MatSelectModule, Badge, DataCell, DataTable, PageHeader],
  template: `
    <div class="page">
      <app-page-header title="Products" subtitle="Every listing, including hidden and paused ones." />

      <form class="filters" role="search" aria-label="Filter products" (submit)="search($event, q.value)">
        <mat-form-field class="wide" subscriptSizing="dynamic">
          <mat-label>Title, seller or company</mat-label>
          <mat-icon matPrefix aria-hidden="true">search</mat-icon>
          <input #q matInput type="search" maxlength="100" [value]="filter('q')" />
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
          <mat-label>State</mat-label>
          <mat-select [value]="filter('stateId')" (selectionChange)="setFilters({ stateId: $event.value })">
            <mat-option value="">Any</mat-option>
            @for (state of states(); track state.id) {
              <mat-option [value]="state.id">{{ state.name }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>Status</mat-label>
          <mat-select [value]="filter('status')" (selectionChange)="setFilters({ status: $event.value })">
            <mat-option value="">Any</mat-option>
            <mat-option value="Active">Active</mat-option>
            <mat-option value="Paused">Paused</mat-option>
            <mat-option value="Hidden">Hidden by admin</mat-option>
          </mat-select>
        </mat-form-field>
      </form>

      <div class="toolbar">
        <p class="muted" role="status">
          {{ status() === 'ready' ? totalCount() + (totalCount() === 1 ? ' product' : ' products') : '' }}
          @if (filter('sellerId')) {
            · one seller
          }
        </p>
        @if (hasFilters()) {
          <button mat-button type="button" (click)="clearFilters()">Clear filters</button>
        }
      </div>

      <app-data-table
        caption="Products"
        [columns]="columns"
        [rows]="rows()"
        [status]="status()"
        [error]="loadError()"
        [page]="page()"
        [pageSize]="pageSize"
        [totalCount]="totalCount()"
        emptyIcon="inventory_2"
        emptyTitle="No products found"
        (retry)="reload()"
        (pageChange)="setPage($event)"
      >
        <ng-template appCell="product" let-row>
          <div class="with-thumb">
            <span class="thumb" aria-hidden="true">
              @if (row.imageUrl) {
                <img [src]="row.imageUrl" alt="" loading="lazy" />
              } @else {
                <mat-icon>image</mat-icon>
              }
            </span>
            <span>
              <a class="cell-title" [routerLink]="['/admin/products', row.id]">{{ row.title }}</a>
              <span class="muted small block">{{ row.categoryName }}</span>
            </span>
          </div>
        </ng-template>
        <ng-template appCell="seller" let-row>
          <a [routerLink]="['/admin/users', row.seller.id]">{{ row.seller.companyName ?? row.seller.fullName }}</a>
          <div class="muted small">{{ row.cityName }}, {{ row.stateName }}</div>
        </ng-template>
        <ng-template appCell="price" let-row>
          {{ price(row) }}
          <div class="muted small">MOQ {{ moq(row) }}</div>
        </ng-template>
        <ng-template appCell="status" let-row>
          <app-badge [variant]="row.status === 'Active' ? 'success' : row.status === 'Hidden' ? 'warning' : 'neutral'" [icon]="row.status === 'Hidden' ? 'visibility_off' : undefined">
            {{ row.status === 'Hidden' ? 'Hidden' : row.status }}
          </app-badge>
        </ng-template>
        <ng-template appCell="quotes" let-row>{{ row.quoteRequests }}</ng-template>
        <ng-template appCell="listed" let-row>{{ row.createdAt | date: 'd MMM y' }}</ng-template>
      </app-data-table>
    </div>
  `,
  styleUrl: './admin-pages.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminProductsPage extends AdminListBase<AdminProductRow> {
  private readonly admin = inject(AdminService);

  protected readonly filterKeys = ['q', 'categoryId', 'stateId', 'status', 'sellerId'] as const;
  protected readonly states = toSignal(inject(ReferenceDataService).getStates().pipe(catchError(() => of<State[]>([]))), { initialValue: [] });
  private readonly tree = toSignal(this.admin.categories().pipe(catchError(() => of<AdminCategory[]>([]))), { initialValue: [] });
  protected readonly categories = computed(() => categoryOptions(this.tree()));

  protected readonly columns: DataColumn<AdminProductRow>[] = [
    { key: 'product', label: 'Product', sortValue: (r) => r.title.toLowerCase() },
    { key: 'seller', label: 'Seller', sortValue: (r) => (r.seller.companyName ?? r.seller.fullName).toLowerCase() },
    { key: 'price', label: 'Price', sortValue: (r) => r.priceMin },
    { key: 'status', label: 'Status', sortValue: (r) => r.status },
    { key: 'quotes', label: 'Quote requests', sortValue: (r) => r.quoteRequests, align: 'end' },
    { key: 'listed', label: 'Listed', sortValue: (r) => r.createdAt },
  ];

  protected fetch(values: QueryValues) {
    return this.admin.products(values);
  }

  protected search(event: Event, q: string): void {
    event.preventDefault();
    this.setFilters({ q });
  }

  protected price(row: AdminProductRow): string {
    return `${formatMoneyRange(row.priceMin, row.priceMax)} / ${row.unitSymbol}`;
  }

  protected moq(row: AdminProductRow): string {
    return formatQuantity(row.minOrderQty, row.unitSymbol);
  }
}
