import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

import { formatMoneyRange, formatQuantity } from '../../../core/listings/listing-format';
import { PublicProductCard } from '../../../core/search/search.models';
import { Badge } from '../badge/badge';
import { trustBadges } from '../trust-badges/trust-badges';

/**
 * A compact, read-only product card for the landing page, Home sections and rows: photo (lazy, space reserved so
 * nothing jumps), category, title, price per unit, minimum order, location and the seller's trust badges. The whole
 * card opens the product page. The seller is anonymous; there is no score and no action button.
 */
@Component({
  selector: 'app-product-tile',
  imports: [RouterLink, MatIcon, Badge],
  template: `
    <article class="tile">
      <div class="photo">
        @if (product().imageUrl; as url) {
          <img [src]="url" [alt]="product().title" loading="lazy" decoding="async" width="400" height="300" />
        } @else {
          <mat-icon aria-hidden="true">image</mat-icon>
        }
      </div>
      <div class="body">
        <p class="category">{{ product().categoryName }}</p>
        @switch (headingLevel()) {
          @case (2) {
            <h2 class="title"><a [routerLink]="['/products', product().id]">{{ product().title }}</a></h2>
          }
          @default {
            <h3 class="title"><a [routerLink]="['/products', product().id]">{{ product().title }}</a></h3>
          }
        }
        <p class="price">{{ price() }} <span class="unit">/ {{ product().unitSymbol }}</span></p>
        <p class="meta">Min. order {{ moq() }}</p>
        <p class="meta location"><mat-icon aria-hidden="true">place</mat-icon>{{ product().cityName }}, {{ product().stateName }}</p>
        @if (badges().length) {
          <div class="badges">
            @for (badge of badges(); track badge.key) {
              <app-badge variant="success" icon="verified">{{ badge.label }}</app-badge>
            }
          </div>
        }
      </div>
    </article>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .tile {
      position: relative;
      display: flex;
      flex-direction: column;
      height: 100%;
      overflow: hidden;
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
      box-shadow: var(--jv-shadow-xs);
      transition: var(--jv-transition-colors);

      &:hover {
        border-color: var(--jv-color-primary-border);
        box-shadow: var(--jv-shadow-md);
      }
      &:focus-within {
        outline: var(--jv-focus-outline);
        outline-offset: var(--jv-focus-outline-offset);
      }
    }
    .photo {
      display: grid;
      place-items: center;
      aspect-ratio: 4 / 3;
      background: var(--jv-color-primary-soft);
      color: var(--jv-color-primary-border);

      img {
        width: 100%;
        height: 100%;
        object-fit: cover;
      }
      mat-icon {
        width: var(--jv-icon-size-lg);
        height: var(--jv-icon-size-lg);
        font-size: var(--jv-icon-size-lg);
      }
    }
    .body {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--jv-space-1);
      padding: var(--jv-space-3) var(--jv-space-4) var(--jv-space-4);
    }
    p {
      margin: 0;
    }
    .category {
      color: var(--jv-color-text-subtle);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-medium);
      letter-spacing: var(--jv-letter-spacing-wide);
      text-transform: uppercase;
    }
    .title {
      display: -webkit-box;
      overflow: hidden;
      margin: 0;
      font-size: var(--jv-font-size-md);
      line-height: var(--jv-line-height-snug);
      -webkit-box-orient: vertical;
      -webkit-line-clamp: 2;

      a {
        color: var(--jv-color-text);
        text-decoration: none;

        // The whole card is the link.
        &::after {
          content: '';
          position: absolute;
          inset: 0;
        }
        &:focus-visible {
          outline: none;
        }
      }
    }
    .price {
      margin-top: var(--jv-space-1);
      color: var(--jv-color-primary);
      font-size: var(--jv-font-size-lg);
      font-weight: var(--jv-font-weight-semibold);
    }
    .unit {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
      font-weight: var(--jv-font-weight-regular);
    }
    .meta {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
    .location {
      display: flex;
      align-items: center;
      gap: var(--jv-space-1);

      mat-icon {
        width: var(--jv-icon-size-sm);
        height: var(--jv-icon-size-sm);
        font-size: var(--jv-icon-size-sm);
      }
    }
    .badges {
      display: flex;
      flex-wrap: wrap;
      gap: var(--jv-space-1);
      margin-top: auto;
      padding-top: var(--jv-space-2);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProductTile {
  readonly product = input.required<PublicProductCard>();
  readonly headingLevel = input<2 | 3>(3);

  protected readonly price = computed(() => formatMoneyRange(this.product().priceMin, this.product().priceMax) ?? '');
  protected readonly moq = computed(() => formatQuantity(this.product().minOrderQty, this.product().unitSymbol));
  /** Every visible seller has a verified email, so that badge would be on every card; the others say more. */
  protected readonly badges = computed(() => trustBadges(this.product().seller, { email: false }));
}
