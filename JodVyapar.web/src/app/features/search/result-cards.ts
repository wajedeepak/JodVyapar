import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { productFacts, requirementFacts } from '../../core/listings/listing-format';
import { ProductCard, RequirementCard } from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { ListingCard, MatchBadge, MatchReasons, OwnerLine } from '../../shared/ui';

const EXTRA_STYLES = `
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
  .matched-for {
    color: var(--jv-color-text-muted);
    font-size: var(--jv-font-size-xs);
    overflow-wrap: anywhere;
  }
`;

/**
 * A product in search results: image, facts, match badge and reasons, seller line. Opening it goes
 * to /products/:id and records MatchOpened with the score shown.
 */
@Component({
  selector: 'app-product-result-card',
  imports: [ListingCard, MatchBadge, MatchReasons, OwnerLine],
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
        @if (product().matchedFor; as mine) {
          <p class="matched-for">Matches your requirement “{{ mine.title }}”</p>
        }
        <app-match-reasons [reasons]="product().match.reasons" />
        <app-owner-line [owner]="product().seller" />
      </div>
    </app-listing-card>
  `,
  styles: EXTRA_STYLES,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProductResultCard {
  private readonly search = inject(SearchService);

  readonly product = input.required<ProductCard>();
  readonly headingLevel = input<2 | 3>(3);

  protected readonly facts = computed(() => productFacts(this.product()));

  protected opened(): void {
    this.search.matchOpened('Product', this.product().id, this.product().match.score);
  }
}

/** A buyer requirement in search results, with match badge, reasons and buyer line. Opens /requirements/:id. */
@Component({
  selector: 'app-requirement-result-card',
  imports: [ListingCard, MatchBadge, MatchReasons, OwnerLine],
  template: `
    <app-listing-card
      [title]="requirement().title"
      [category]="requirement().parentCategoryName + ' › ' + requirement().categoryName"
      [facts]="facts()"
      [headingLevel]="headingLevel()"
      [link]="['/requirements', requirement().id]"
      (opened)="opened()"
    >
      <app-match-badge listingBadge [score]="requirement().match.score" [label]="requirement().match.label" />
      <div listingExtra class="extra">
        @if (requirement().matchedFor; as mine) {
          <p class="matched-for">Matches your product “{{ mine.title }}”</p>
        }
        <app-match-reasons [reasons]="requirement().match.reasons" />
        <app-owner-line [owner]="requirement().buyer" />
      </div>
    </app-listing-card>
  `,
  styles: EXTRA_STYLES,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequirementResultCard {
  private readonly search = inject(SearchService);

  readonly requirement = input.required<RequirementCard>();
  readonly headingLevel = input<2 | 3>(3);

  protected readonly facts = computed(() => requirementFacts(this.requirement()));

  protected opened(): void {
    this.search.matchOpened('Requirement', this.requirement().id, this.requirement().match.score);
  }
}
