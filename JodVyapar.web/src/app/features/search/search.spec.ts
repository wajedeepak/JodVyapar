import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, convertToParamMap, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../../environments/environment';
import { UserRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { Category } from '../../core/reference/reference-data.service';
import { activeFilterCount, filtersFromParams, filtersToParams, hasSearchInput } from '../../core/search/search-filters';
import { EMPTY_FILTERS, ProductCard, ProductDetail, SearchResult } from '../../core/search/search.models';
import { matchBadgeText } from '../../shared/ui';
import { storeTestSession } from '../../testing/session';
import { ProductDetailPage } from './product-detail-page';
import { ProductResultCard } from './result-cards';
import { splitCategory } from './search-filters-form';
import { SearchPage, priceChipLabel } from './search-page';

const api = environment.apiBaseUrl;

const seller = {
  cityName: 'Mumbai',
  stateName: 'Maharashtra',
  isEmailVerified: true,
  isGstinVerified: true,
  memberSince: '2026-03-01T00:00:00Z',
  hasGstin: true,
  isDocumentsVerified: false,
};

const productCard: ProductCard = {
  id: 'p1',
  title: 'Combed cotton yarn',
  parentCategoryName: 'Textiles',
  categoryName: 'Yarn & Fibre',
  priceMin: 180,
  priceMax: 220,
  unitSymbol: 'kg',
  minOrderQty: 100,
  cityName: 'Mumbai',
  stateName: 'Maharashtra',
  imageUrl: null,
  seller,
  match: { score: 92, label: 'Best', reasons: [{ text: 'Same category', isPositive: true }] },
  createdAt: '2026-11-01T00:00:00Z',
};

function result(items: ProductCard[], extra: Partial<SearchResult> = {}): SearchResult {
  return { items, page: 1, pageSize: 12, totalCount: items.length, hiddenByUnitCount: 0, ...extra };
}

describe('search helpers', () => {
  it('labels match scores', () => {
    expect(matchBadgeText(92, 'Best')).toBe('92% Best Match');
    expect(matchBadgeText(78, 'Good')).toBe('78% Good Match');
    expect(matchBadgeText(45, 'None')).toBe('45% match');
  });

  it('reads filters from the URL and ignores bad values', () => {
    const filters = filtersFromParams(
      convertToParamMap({ q: 'yarn', categoryId: 'c1', cityId: 'city-without-state', priceMin: '500', priceMax: '100', sort: 'cheapest' }),
    );
    expect(filters).toEqual({ ...EMPTY_FILTERS, q: 'yarn', categoryId: 'c1', priceMin: 100, priceMax: 500 });
    expect(filtersFromParams(convertToParamMap({ priceMin: '-5', sort: 'newest' }))).toEqual({ ...EMPTY_FILTERS, sort: 'newest' });
  });

  it('writes only the filters that are set', () => {
    expect(filtersToParams({ ...EMPTY_FILTERS, q: ' yarn ', stateId: 's1', cityId: 'c1' })).toEqual({
      q: 'yarn',
      categoryId: null,
      stateId: 's1',
      cityId: 'c1',
      priceMin: null,
      priceMax: null,
      priceUnitId: null,
      sort: null,
    });
  });

  it('counts filters but not text or sort', () => {
    const filters = { ...EMPTY_FILTERS, q: 'yarn', categoryId: 'c', stateId: 's', cityId: 'c', priceMax: 10, sort: 'newest' as const };
    expect(activeFilterCount(filters)).toBe(3);
    expect(hasSearchInput({ ...EMPTY_FILTERS, sort: 'newest' })).toBe(false);
    expect(hasSearchInput({ ...EMPTY_FILTERS, q: 'yarn' })).toBe(true);
  });

  it('splits a category filter into category and subcategory', () => {
    const tree: Category[] = [{ id: 'tex', name: 'Textiles', slug: 'textiles', children: [{ id: 'yarn', name: 'Yarn', slug: 'yarn', children: [] }] }];
    expect(splitCategory(tree, 'tex')).toEqual({ parent: 'tex', sub: '' });
    expect(splitCategory(tree, 'yarn')).toEqual({ parent: 'tex', sub: 'yarn' });
    expect(splitCategory(tree, 'gone')).toEqual({ parent: '', sub: '' });
  });

  it('describes the price chip', () => {
    expect(priceChipLabel(100, 500)).toBe('Price ₹100 – ₹500');
    expect(priceChipLabel(100, null)).toBe('Price from ₹100');
    expect(priceChipLabel(null, 500)).toBe('Price up to ₹500');
  });
});

describe('SearchPage', () => {
  async function setup(roles: UserRole[], url = '/search') {
    localStorage.clear();
    storeTestSession(roles);
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'search', component: SearchPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url, SearchPage);
    const http = TestBed.inject(HttpTestingController);
    const el = harness.routeNativeElement as HTMLElement;
    const settle = async () => {
      TestBed.tick();
      await harness.fixture.whenStable();
      harness.detectChanges();
    };
    return { harness, http, el, settle, auth: TestBed.inject(AuthService) };
  }

  const isSearch = (r: { url: string }) => r.url === `${api}/search/products`;

  it('searches products in Buying mode with the filters from the URL', async () => {
    const { http, el, settle } = await setup(['Buyer'], '/search?q=yarn&stateId=s1&priceMax=200&sort=newest');
    TestBed.tick();

    const request: TestRequest = http.expectOne(isSearch);
    expect(request.request.params.get('q')).toBe('yarn');
    expect(request.request.params.get('stateId')).toBe('s1');
    expect(request.request.params.get('priceMax')).toBe('200');
    expect(request.request.params.get('sort')).toBe('newest');
    expect(request.request.params.get('page')).toBe('1');
    request.flush(result([productCard]));
    await settle();

    const card = el.querySelector('app-product-result-card');
    expect(el.querySelector('h1')?.textContent).toContain('Find products');
    expect(card?.textContent).toContain('92% Best Match');
    expect(card?.textContent).toContain('Seller in Mumbai, Maharashtra');
    expect(card?.textContent).toContain('Member since Mar 2026');
    expect(card?.querySelector('a[href^="/profile"]')).toBeNull();
    expect(el.textContent).not.toContain('@');
  });

  it('shows an enabled "Request quote" on cards', async () => {
    const { http, el, settle } = await setup(['Buyer'], '/search?q=yarn');
    TestBed.tick();
    http.expectOne(isSearch).flush(result([productCard]));
    await settle();

    const quote = Array.from(el.querySelectorAll('app-product-result-card button')).find((b) => b.textContent?.includes('Request quote'));
    expect(quote).toBeDefined();
    expect((quote as HTMLButtonElement).disabled).toBe(false);
  });

  it('asks what the buyer needs, without calling the API, when there is no text or filter', async () => {
    const { http, el, settle } = await setup(['Buyer']);
    TestBed.tick();
    await settle();

    http.expectNone(isSearch);
    expect(el.textContent).toContain('Search for what you need');
  });

  it('offers to clear the search when nothing is found', async () => {
    const { http, el, settle } = await setup(['Buyer'], '/search?q=nothing');
    TestBed.tick();
    http.expectOne(isSearch).flush(result([]));
    await settle();

    expect(el.textContent).toContain('No results');
    expect(el.textContent).toContain('Clear search and filters');
  });

  it('shows an error with Retry', async () => {
    const { http, el, settle } = await setup(['Buyer'], '/search?q=yarn');
    TestBed.tick();
    http.expectOne(isSearch).flush({}, { status: 500, statusText: 'Server Error' });
    await settle();

    const retry = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Retry'));
    expect(retry).toBeDefined();
    retry!.click();
    TestBed.tick();
    http.expectOne(isSearch).flush(result([productCard]));
  });

  it('loads more results onto the list', async () => {
    const { http, el, settle } = await setup(['Buyer'], '/search?q=yarn');
    TestBed.tick();
    http.expectOne(isSearch).flush(result([productCard], { totalCount: 2 }));
    await settle();

    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Load more'))!.click();
    TestBed.tick();
    const more = http.expectOne(isSearch);
    expect(more.request.params.get('page')).toBe('2');
    more.flush(result([{ ...productCard, id: 'p2' }], { page: 2, totalCount: 2 }));
    await settle();

    expect(el.querySelectorAll('app-product-result-card').length).toBe(2);
  });

});

@Component({ template: '' })
class BlankPage {}

describe('ProductResultCard', () => {
  it('opens the product page and records MatchOpened with the shown score', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'products/:id', component: BlankPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(ProductResultCard);
    fixture.componentRef.setInput('product', productCard);
    fixture.detectChanges();

    (fixture.nativeElement as HTMLElement).querySelector<HTMLAnchorElement>('a.title-link')!.click();
    await fixture.whenStable();

    const request = TestBed.inject(HttpTestingController).expectOne(`${api}/activity/match-opened`);
    expect(request.request.body).toEqual({ productId: 'p1', score: 92 });
    expect(TestBed.inject(Router).url).toBe('/products/p1');
  });
});

describe('ProductDetailPage', () => {
  const detail: ProductDetail = {
    product: {
      id: 'p1',
      title: 'Combed cotton yarn',
      description: 'Ring-spun, on cones.',
      parentCategoryName: 'Textiles',
      categoryName: 'Yarn & Fibre',
      priceMin: 180,
      priceMax: 220,
      unitSymbol: 'kg',
      minOrderQty: 100,
      stateName: 'Maharashtra',
      cityName: 'Mumbai',
      keywords: ['cotton'],
      images: [],
      createdAt: '2026-11-01T00:00:00Z',
    },
    seller,
    isOwn: false,
  };

  function setup(body: ProductDetail) {
    localStorage.clear();
    storeTestSession(['Buyer', 'Seller']);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(ProductDetailPage);
    fixture.componentRef.setInput('id', 'p1');
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne(`${api}/products/p1/public`).flush(body);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const quote = () => Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Request quote'));
    return { el, quote };
  }

  it('shows the seller only as a location with badges and member-since, with Request quote and Report', () => {
    const { el, quote } = setup(detail);

    expect(el.querySelector('h1')?.textContent).toContain('Combed cotton yarn');
    expect(el.textContent).toContain('Seller in Mumbai, Maharashtra');
    expect(el.textContent).toContain('Member since March 2026');
    expect(el.textContent).toContain('GSTIN verified');
    expect(el.querySelector('a[href^="/profile"]')).toBeNull();
    expect(quote()?.disabled).toBe(false);
    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.includes('Report'))).toBe(true);
  });

  it('hides Request quote on your own product and offers Edit instead', () => {
    const { el, quote } = setup({ ...detail, isOwn: true });

    expect(quote()).toBeUndefined();
    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.includes('Report'))).toBe(false);
    expect(el.textContent).toContain('This is your product, as buyers see it.');
    expect(el.querySelector('a[href="/products/p1/edit"]')).not.toBeNull();
  });
});
