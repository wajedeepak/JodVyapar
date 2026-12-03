import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { AuthService } from '../../core/auth/auth.service';
import { loadable } from '../../core/public/loadable';
import { PopularCategory, PublicCategory, categoryIcon, productCountLabel } from '../../core/public/public-catalog.models';
import { PublicCatalogService } from '../../core/public/public-catalog.service';
import { PublicProductCard } from '../../core/search/search.models';
import { CategoryTile, DiscoverySection, ProductTile } from '../../shared/ui';

/**
 * The discovery sections of the landing page and Home: Explore by industry, Popular categories, Trending products and
 * Recently added, from the public catalogue. Each hides itself when it has nothing. Signed in, the API leaves out the
 * user's own products. Category tiles open the buyer search for Buyer holders and the public browse for everyone else
 * (visitors, seller-only users); product tiles open the product page (read-only for sellers: no "Request quote").
 */
@Component({
  selector: 'app-discovery-sections',
  imports: [NgTemplateOutlet, CategoryTile, DiscoverySection, ProductTile],
  template: `
    @if (order() === 'landing') {
      <ng-container [ngTemplateOutlet]="industriesSection" />
    }

    <app-discovery-section
      heading="Popular categories"
      headingId="popular-heading"
      subtitle="What buyers are looking for right now."
      layout="grid"
      [placeholderCount]="8"
      [status]="popular.state().status"
      [empty]="!popular.state().value.length"
      [error]="popular.state().error"
      (retry)="popular.reload()"
    >
      @for (category of popular.state().value; track category.id) {
        <li>
          <app-category-tile
            [name]="category.name"
            [overline]="category.parentName"
            [icon]="icon(category.parentSlug)"
            [countLabel]="count(category.productCount)"
            [link]="categoryLink()"
            [queryParams]="{ categoryId: category.id }"
          />
        </li>
      }
    </app-discovery-section>

    <app-discovery-section
      heading="Trending products"
      headingId="trending-heading"
      subtitle="Most requested for quotes in the last 30 days."
      [status]="trending.state().status"
      [empty]="!trending.state().value.length"
      [error]="trending.state().error"
      (retry)="trending.reload()"
    >
      @for (product of trending.state().value; track product.id) {
        <li><app-product-tile [product]="product" /></li>
      }
    </app-discovery-section>

    <app-discovery-section
      heading="Recently added"
      headingId="recent-heading"
      subtitle="New listings from sellers across India."
      seeAllLink="/browse"
      [seeAllParams]="{ sort: 'newest' }"
      [status]="recent.state().status"
      [empty]="!recent.state().value.length"
      [error]="recent.state().error"
      (retry)="recent.reload()"
    >
      @for (product of recent.state().value; track product.id) {
        <li><app-product-tile [product]="product" /></li>
      }
    </app-discovery-section>

    @if (order() === 'home') {
      <ng-container [ngTemplateOutlet]="industriesSection" />
    }

    <ng-template #industriesSection>
      <app-discovery-section
        heading="Explore by industry"
        headingId="industries-heading"
        layout="grid"
        [placeholderCount]="8"
        [status]="industries.state().status"
        [empty]="!withProducts().length"
        [error]="industries.state().error"
        (retry)="industries.reload()"
      >
        @for (industry of withProducts(); track industry.id) {
          <li>
            <app-category-tile
              [name]="industry.name"
              [icon]="icon(industry.slug)"
              [countLabel]="count(industry.productCount)"
              [link]="categoryLink()"
              [queryParams]="{ categoryId: industry.id }"
            />
          </li>
        }
      </app-discovery-section>
    </ng-template>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-10);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DiscoverySections {
  private readonly catalog = inject(PublicCatalogService);
  private readonly auth = inject(AuthService);

  /** "landing": industries first. "home": industries last, after the product rows. */
  readonly order = input<'landing' | 'home'>('landing');

  protected readonly industries = loadable(() => this.catalog.categories(), [] as PublicCategory[]);
  protected readonly popular = loadable(() => this.catalog.popularCategories(), [] as PopularCategory[]);
  protected readonly trending = loadable(() => this.catalog.trending(), [] as PublicProductCard[]);
  protected readonly recent = loadable(() => this.catalog.recent(), [] as PublicProductCard[]);

  /** Industries without products are left out here (the search dropdowns still list them). */
  protected readonly withProducts = computed(() => this.industries.state().value.filter((c) => c.productCount > 0));

  /** Buyer holders get the scored search with the category chosen; visitors and sellers the public browse. */
  protected readonly categoryLink = computed(() => (this.auth.isLoggedIn() && this.auth.hasRole('Buyer') ? '/search' : '/browse'));

  protected icon(slug: string): string {
    return categoryIcon(slug);
  }

  protected count(n: number): string {
    return productCountLabel(n);
  }
}
