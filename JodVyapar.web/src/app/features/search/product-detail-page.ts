import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';

import { formatDate, productFacts } from '../../core/listings/listing-format';
import { ProductDetail } from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { AlertBanner, Badge, EmptyState, SellerCard, Skeleton } from '../../shared/ui';
import { RequestQuoteButton } from '../deals/request-quote';
import { ReportButton } from '../deals/report';
import { ListingDetailBase } from './listing-detail-base';

/**
 * /products/:id: a product page opened from search results (read-only). The seller is anonymous until a
 * deal is finalized; sellers can preview their own products here.
 */
@Component({
  selector: 'app-product-detail-page',
  imports: [RouterLink, MatButtonModule, MatIcon, AlertBanner, Badge, EmptyState, SellerCard, Skeleton, RequestQuoteButton, ReportButton],
  template: `
    @switch (status()) {
      @case ('loading') {
        <div class="detail" aria-busy="true">
          <span class="jv-sr-only" role="status">Loading product…</span>
          <div class="main"><app-skeleton shape="block" /><app-skeleton shape="title" width="70%" /><app-skeleton width="50%" /></div>
          <app-skeleton shape="block" />
        </div>
      }

      @case ('not-found') {
        <section class="card">
          <app-empty-state
            icon="inventory_2"
            title="Product not found"
            message="This product doesn't exist or is no longer listed."
            [headingLevel]="1"
          >
            <div emptyStateActions>
              <a mat-flat-button routerLink="/">Back to home</a>
            </div>
          </app-empty-state>
        </section>
      }

      @case ('error') {
        <h1 class="jv-sr-only">Product</h1>
        <app-alert-banner type="error" title="Couldn't load this product">
          <p>{{ loadError() }}</p>
          <button mat-button type="button" class="jv-banner-action" (click)="reload()">Retry</button>
        </app-alert-banner>
      }

      @case ('ready') {
        @if (detail(); as d) {
          @if (d.isOwn) {
            <a class="back" routerLink="/my/products"><mat-icon aria-hidden="true">arrow_back</mat-icon>My products</a>
          } @else {
            <a class="back" routerLink="/search"><mat-icon aria-hidden="true">arrow_back</mat-icon>Back to search</a>
          }

          @if (d.isOwn) {
            <app-alert-banner type="info">
              <p>This is your product, as buyers see it.</p>
              <a mat-button class="jv-banner-action" [routerLink]="['/products', d.product.id, 'edit']">Edit product</a>
            </app-alert-banner>
          }

          <div class="detail">
            <article class="main">
              <div class="gallery">
                <div class="photo">
                  @if (selectedImage(); as image) {
                    <img [src]="image.url" [alt]="'Photo ' + (selected() + 1) + ' of ' + d.product.images.length + ': ' + d.product.title" />
                  } @else {
                    <mat-icon aria-hidden="true">image</mat-icon>
                    <span class="jv-sr-only">No photos</span>
                  }
                </div>
                @if (d.product.images.length > 1) {
                  <ul class="thumbs" aria-label="Photos">
                    @for (image of d.product.images; track image.id; let i = $index) {
                      <li>
                        <button
                          type="button"
                          [class.is-selected]="i === selected()"
                          [attr.aria-pressed]="i === selected()"
                          [attr.aria-label]="'Show photo ' + (i + 1) + ' of ' + d.product.images.length"
                          (click)="selected.set(i)"
                        >
                          <img [src]="image.url" alt="" loading="lazy" />
                        </button>
                      </li>
                    }
                  </ul>
                }
              </div>

              <div class="heading">
                <p class="category">{{ d.product.parentCategoryName }} › {{ d.product.categoryName }}</p>
                <h1>{{ d.product.title }}</h1>
              </div>

              <ul class="facts">
                @for (fact of facts(); track fact.text) {
                  <li><mat-icon aria-hidden="true">{{ fact.icon }}</mat-icon>{{ fact.text }}</li>
                }
                <li><mat-icon aria-hidden="true">event</mat-icon>Listed on {{ listedOn() }}</li>
              </ul>

              @if (d.product.description) {
                <section class="section">
                  <h2>Description</h2>
                  <p class="description">{{ d.product.description }}</p>
                </section>
              }

              @if (d.product.keywords.length) {
                <section class="section">
                  <h2>Keywords</h2>
                  <div class="keywords">
                    @for (keyword of d.product.keywords; track keyword) {
                      <app-badge>{{ keyword }}</app-badge>
                    }
                  </div>
                </section>
              }
            </article>

            <div class="owner">
              <app-seller-card [seller]="d.seller">
                @if (!d.isOwn) {
                  <app-request-quote-button [product]="d.product" />
                }
              </app-seller-card>
              @if (!d.isOwn) {
                <app-report-button targetType="Product" [targetId]="d.product.id" />
              }
            </div>
          </div>
        }
      }
    }
  `,
  styleUrl: './listing-detail.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProductDetailPage extends ListingDetailBase<ProductDetail> {
  private readonly search = inject(SearchService);

  protected readonly selected = signal(0);
  protected readonly selectedImage = computed(() => {
    const images = this.detail()?.product.images ?? [];
    return images[Math.min(this.selected(), images.length - 1)] ?? null;
  });
  protected readonly facts = computed(() => {
    const detail = this.detail();
    return detail ? productFacts(detail.product) : [];
  });
  protected readonly listedOn = computed(() => {
    const detail = this.detail();
    return detail ? formatDate(detail.product.createdAt) : '';
  });

  protected fetch(id: string): Observable<ProductDetail> {
    this.selected.set(0);
    return this.search.getProduct(id);
  }

  protected pageTitle(detail: ProductDetail): string {
    return detail.product.title;
  }
}
