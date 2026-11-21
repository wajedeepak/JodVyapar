import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { productFacts } from '../../core/listings/listing-format';
import { ProductCard } from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { ListingCard, MatchBadge, MatchReasons, SellerLine } from '../../shared/ui';
import { RequestQuoteButton } from '../deals/request-quote';

/**
 * A product in search results: image, facts, match badge and reasons, the anonymous seller line and
 * "Request quote" (search never returns the buyer's own products). Opening it goes to /products/:id
 * and records MatchOpened with the score shown.
 */
@Component({
  selector: 'app-product-result-card',
  imports: [ListingCard, MatchBadge, MatchReasons, RequestQuoteButton, SellerLine],
  template: `
    <app-listing-card
      [title]="product().title"
      [category]="product().parentCategoryName + ' › ' + product().categoryName"
      [facts]="facts()"
      [showImage]="true"
      [imageUrl]="product().imageUrl"
      [headingLevel]="headingLevel()"
      [link]="['/products', product().id]"
      (opened)="opened()"
    >
      <app-match-badge listingBadge [score]="product().match.score" [label]="product().match.label" />
      <div listingExtra class="extra">
        <app-match-reasons [reasons]="product().match.reasons" />
        <app-seller-line [seller]="product().seller" />
      </div>
      <app-request-quote-button listingActions class="quote" [product]="product()" />
    </app-listing-card>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .extra {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      padding-top: var(--jv-space-2);
      border-top: var(--jv-border-width) solid var(--jv-color-border);
    }
    .quote {
      flex: 1;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProductResultCard {
  private readonly search = inject(SearchService);

  readonly product = input.required<ProductCard>();
  readonly headingLevel = input<2 | 3>(3);

  protected readonly facts = computed(() => productFacts(this.product()));

  protected opened(): void {
    this.search.matchOpened(this.product().id, this.product().match.score);
  }
}
