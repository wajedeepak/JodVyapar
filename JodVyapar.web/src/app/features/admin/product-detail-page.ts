import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Observable, filter } from 'rxjs';

import { AdminProductDetail, REPORT_REASON_LABELS } from '../../core/admin/admin.models';
import { AdminService } from '../../core/admin/admin.service';
import { formatMoneyRange, formatQuantity } from '../../core/listings/listing-format';
import { AlertBanner, Badge, EmptyState, PrimaryButton, Skeleton, askReason, confirm } from '../../shared/ui';
import { ListingDetailBase } from '../search/listing-detail-base';
import { AdminActionRunner } from './admin-actions';

/**
 * /admin/products/:id: the listing with its seller's full identity, deal and report counts, and Hide (reason
 * required; the seller sees it) or Restore. Hiding takes it out of search, product pages and new quote requests.
 */
@Component({
  selector: 'app-admin-product-page',
  imports: [DatePipe, RouterLink, MatButtonModule, MatIcon, AlertBanner, Badge, EmptyState, PrimaryButton, Skeleton],
  template: `
    <div class="page">
      <a class="back" routerLink="/admin/products"><mat-icon aria-hidden="true">arrow_back</mat-icon>Products</a>
      @switch (status()) {
        @case ('loading') {
          <div aria-busy="true"><span class="jv-sr-only" role="status">Loading product…</span><app-skeleton shape="block" /></div>
        }
        @case ('not-found') {
          <app-empty-state icon="inventory_2" title="Product not found" message="This product doesn't exist or was deleted by its seller." [headingLevel]="1" />
        }
        @case ('error') {
          <h1 class="jv-sr-only">Product</h1>
          <app-alert-banner type="error" title="Couldn't load this product">
            <p>{{ loadError() }}</p>
            <button mat-button type="button" class="jv-banner-action" (click)="reload()">Retry</button>
          </app-alert-banner>
        }
        @case ('ready') {
          @if (detail(); as p) {
            <header class="panel">
              <div class="toolbar">
                <div>
                  <h1>{{ p.title }}</h1>
                  <p class="muted">{{ p.categoryName }}{{ p.isCategoryActive ? '' : ' (inactive category)' }}</p>
                </div>
                <div class="actions">
                  @if (p.isHidden) {
                    <app-primary-button label="Restore" loadingLabel="Restoring…" [loading]="busy()" (click)="restore(p)" />
                  } @else {
                    <button mat-stroked-button type="button" class="danger" [disabled]="busy()" (click)="hide(p)">
                      <mat-icon aria-hidden="true">visibility_off</mat-icon>Hide
                    </button>
                  }
                </div>
              </div>
              <div class="badges">
                <app-badge [variant]="p.status === 'Active' ? 'success' : p.status === 'Hidden' ? 'warning' : 'neutral'">{{ p.status }}</app-badge>
              </div>
              @if (p.isHidden) {
                <app-alert-banner type="warning" title="Hidden by admin">
                  <p>{{ p.hiddenAt | date: 'd MMM y, h:mm a' }}{{ p.hiddenByName ? ' by ' + p.hiddenByName : '' }}: {{ p.hiddenReason }}</p>
                </app-alert-banner>
              }
            </header>

            <div class="grid-2">
              <section class="panel" aria-labelledby="listing-heading">
                <h2 id="listing-heading">Listing</h2>
                @if (p.images.length) {
                  <div class="badges">
                    @for (image of p.images; track image.id) {
                      <span class="thumb"><img [src]="image.url" [alt]="'Photo ' + image.sortOrder" /></span>
                    }
                  </div>
                }
                <dl class="details">
                  <dt>Price</dt><dd>{{ price(p) }}</dd>
                  <dt>Minimum order</dt><dd>{{ moq(p) }}</dd>
                  <dt>Location</dt><dd>{{ p.cityName }}, {{ p.stateName }}</dd>
                  <dt>Keywords</dt><dd>{{ p.keywords.join(', ') || '–' }}</dd>
                  <dt>Description</dt><dd>{{ p.description ?? '–' }}</dd>
                  <dt>Listed</dt><dd>{{ p.createdAt | date: 'd MMM y, h:mm a' }}</dd>
                  <dt>Updated</dt><dd>{{ p.updatedAt | date: 'd MMM y, h:mm a' }}</dd>
                  <dt>Deals</dt><dd>{{ p.quoteRequests }} quote requests ({{ p.openDeals }} open, {{ p.finalizedDeals }} finalized)</dd>
                </dl>
              </section>

              <section class="panel" aria-labelledby="seller-heading">
                <h2 id="seller-heading">Seller</h2>
                <dl class="details">
                  <dt>Name</dt><dd><a [routerLink]="['/admin/users', p.seller.userId]">{{ p.seller.fullName }}</a></dd>
                  <dt>Company</dt><dd>{{ p.seller.companyName }}</dd>
                  <dt>Email</dt><dd><a [href]="'mailto:' + p.seller.email">{{ p.seller.email }}</a></dd>
                  <dt>Mobile</dt><dd>+91 {{ p.seller.mobile }}</dd>
                  <dt>GSTIN</dt><dd>{{ p.seller.gstin ?? '–' }}</dd>
                  <dt>Location</dt><dd>{{ p.seller.cityName }}, {{ p.seller.stateName }}</dd>
                </dl>
              </section>
            </div>

            <section class="panel" aria-labelledby="reports-heading">
              <h2 id="reports-heading">Reports</h2>
              @if (p.reports.length) {
                <ul class="list">
                  @for (r of p.reports; track r.id) {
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
export class AdminProductPage extends ListingDetailBase<AdminProductDetail> {
  private readonly admin = inject(AdminService);
  private readonly dialog = inject(MatDialog);
  private readonly actions = inject(AdminActionRunner);

  protected readonly busy = signal(false);

  protected fetch(id: string): Observable<AdminProductDetail> {
    return this.admin.product(id);
  }

  protected pageTitle(product: AdminProductDetail): string {
    return `${product.title} | Admin`;
  }

  protected reasonLabel(reason: string): string {
    return REPORT_REASON_LABELS[reason] ?? reason;
  }

  protected price(p: AdminProductDetail): string {
    return `${formatMoneyRange(p.priceMin, p.priceMax)} / ${p.unitSymbol}`;
  }

  protected moq(p: AdminProductDetail): string {
    return formatQuantity(p.minOrderQty, p.unitSymbol);
  }

  protected hide(product: AdminProductDetail): void {
    askReason(this.dialog, {
      title: 'Hide this product?',
      message: 'Buyers stop seeing it in search and on its page, and no new quote requests can start. The seller sees the reason. Open deals continue.',
      confirmLabel: 'Hide product',
      destructive: true,
    }).subscribe((reason) => {
      this.busy.set(true);
      this.actions.run(this.admin.hideProduct(product.id, reason), 'Product hidden.', (p) => this.detail.set(p), () => this.busy.set(false));
    });
  }

  protected restore(product: AdminProductDetail): void {
    confirm(this.dialog, { title: 'Restore this product?', message: 'Buyers can find it and request quotes again.', confirmLabel: 'Restore' })
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.busy.set(true);
        this.actions.run(this.admin.restoreProduct(product.id), 'Product restored.', (p) => this.detail.set(p), () => this.busy.set(false));
      });
  }
}
