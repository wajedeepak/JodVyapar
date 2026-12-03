import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../environments/environment';
import { routes } from '../app.routes';
import { PopularCategory, PublicCategory, categoryIcon, productCountLabel } from '../core/public/public-catalog.models';
import { ProductDetail, PublicProductCard } from '../core/search/search.models';
import { storeTestSession } from '../testing/session';
import { preselectedRoles } from './auth/register/register-page';
import { quoteReturnUrl } from './deals/request-quote';
import { DiscoverySections } from './public/discovery-sections';
import { heroSearchParams } from './public/landing-page';
import { productDescription } from './search/product-detail-page';

const api = environment.apiBaseUrl;
const pub = `${api}/public`;

const seller = {
  cityName: 'Chennai',
  stateName: 'Tamil Nadu',
  isEmailVerified: true,
  isGstinVerified: false,
  memberSince: '2026-01-10T00:00:00Z',
  hasGstin: true,
  isDocumentsVerified: true,
};

function card(id: string, title: string): PublicProductCard {
  return {
    id,
    title,
    parentCategoryName: 'Agriculture',
    categoryName: 'Spices',
    priceMin: 140,
    priceMax: 180,
    unitSymbol: 'kg',
    minOrderQty: 50,
    cityName: 'Chennai',
    stateName: 'Tamil Nadu',
    imageUrl: `/api/v1/media/product-images/${id}`,
    seller,
    createdAt: '2026-12-01T00:00:00Z',
  };
}

const industries: PublicCategory[] = [
  { id: 'agri', name: 'Agriculture', slug: 'agriculture', productCount: 12 },
  { id: 'chem', name: 'Chemicals', slug: 'chemicals', productCount: 0 },
  { id: 'new', name: 'Toys', slug: 'toys', productCount: 3 },
];
const popular: PopularCategory[] = [
  { id: 'spices', name: 'Spices', slug: 'spices', parentId: 'agri', parentName: 'Agriculture', parentSlug: 'agriculture', productCount: 5 },
];

const detail: ProductDetail = {
  product: {
    id: 'p1',
    title: 'Turmeric powder',
    description: 'Salem turmeric.',
    parentCategoryName: 'Agriculture',
    categoryName: 'Spices',
    priceMin: 140,
    priceMax: 180,
    unitSymbol: 'kg',
    minOrderQty: 50,
    stateName: 'Tamil Nadu',
    cityName: 'Chennai',
    keywords: ['turmeric'],
    images: [],
    createdAt: '2026-12-01T00:00:00Z',
  } as unknown as ProductDetail['product'],
  seller,
  isOwn: false,
};

async function start(url: string) {
  TestBed.configureTestingModule({
    providers: [provideRouter(routes, withComponentInputBinding()), provideHttpClient(), provideHttpClientTesting()],
  });
  const harness = await RouterTestingHarness.create(url);
  return {
    harness,
    http: TestBed.inject(HttpTestingController),
    router: TestBed.inject(Router),
    el: () => harness.fixture.nativeElement as HTMLElement,
  };
}

/** Answers the four discovery requests (and the categories the hero search uses). */
function flushDiscovery(http: HttpTestingController, data: { industries: PublicCategory[]; popular: PopularCategory[]; trending: PublicProductCard[]; recent: PublicProductCard[] }) {
  http.expectOne(`${pub}/categories`).flush(data.industries);
  http.expectOne(`${pub}/categories/popular`).flush(data.popular);
  http.expectOne(`${pub}/products/trending`).flush(data.trending);
  http.expectOne(`${pub}/products/recent`).flush(data.recent);
  http.match(`${api}/reference/categories`).forEach((r) => r.flush([]));
}

beforeEach(() => localStorage.clear());

// ===================== Pure helpers =====================

describe('public catalogue helpers', () => {
  it('opens a typed category by name, otherwise searches the text', () => {
    const categories = [{ id: 'agri', name: 'Agriculture', slug: 'agriculture', children: [{ id: 'spices', name: 'Spices', slug: 'spices', children: [] }] }];
    expect(heroSearchParams('  spices ', categories)).toEqual({ categoryId: 'spices' });
    expect(heroSearchParams('AGRICULTURE', categories)).toEqual({ categoryId: 'agri' });
    expect(heroSearchParams('turmeric', categories)).toEqual({ q: 'turmeric' });
    expect(heroSearchParams('   ', categories)).toEqual({});
  });

  it('maps industry icons by slug, with a fallback, and words counts', () => {
    expect(categoryIcon('agriculture')).toBe('agriculture');
    expect(categoryIcon('toys')).toBe('category');
    expect(productCountLabel(1)).toBe('1 product');
    expect(productCountLabel(1200)).toBe('1,200 products');
  });

  it('builds the return address and the role preset of the sign-in flow', () => {
    expect(quoteReturnUrl('p1')).toBe('/products/p1?quote=1');
    expect(preselectedRoles('Buyer')).toEqual(['Buyer']);
    expect(preselectedRoles('Seller')).toEqual(['Seller']);
    expect(preselectedRoles('Admin')).toEqual([]);
    expect(preselectedRoles(undefined)).toEqual([]);
  });

  it('describes a product page for search engines without naming the seller', () => {
    expect(productDescription(detail)).toBe(
      'Turmeric powder, ₹140 – ₹180 per kg, minimum order 50 kg, from a seller in Chennai, Tamil Nadu. Request a quote on JodVyapar.',
    );
  });
});

// ===================== Landing page =====================

describe('landing page', () => {
  it('shows the hero, the sections with data, how it works and the trust points to a visitor', async () => {
    const { harness, http, el } = await start('/');
    flushDiscovery(http, { industries, popular, trending: [card('t1', 'Cumin seeds')], recent: [card('r1', 'Turmeric powder'), card('r2', 'Basmati rice')] });
    harness.detectChanges();

    const text = el().textContent ?? '';
    expect(el().querySelector('h1')?.textContent).toContain('Buy and sell across India');
    // The hero runs edge to edge; other public pages get the app pages' margins.
    expect(el().querySelector('main')?.classList).toContain('full-width');
    expect(el().querySelector('a[href="/auth/register?role=Buyer"]')?.textContent).toContain('Start buying');
    expect(el().querySelector('a[href="/auth/register?role=Seller"]')?.textContent).toContain('Start selling');
    expect(el().querySelector('a[href="/auth/login"]')?.textContent).toContain('Sign in');

    // Industries with products only (Chemicals has none); visitors browse.
    const industryLinks = Array.from(el().querySelectorAll('section[aria-labelledby="industries-heading"] a')).map((a) => a.getAttribute('href'));
    expect(industryLinks).toEqual(['/browse?categoryId=agri', '/browse?categoryId=new']);
    expect(text).not.toContain('Chemicals');

    expect(el().querySelector('section[aria-labelledby="popular-heading"]')?.textContent).toContain('Spices');
    expect(el().querySelectorAll('section[aria-labelledby="trending-heading"] app-product-tile')).toHaveLength(1);
    expect(el().querySelectorAll('section[aria-labelledby="recent-heading"] app-product-tile')).toHaveLength(2);
    expect(el().querySelector('app-product-tile img')?.getAttribute('loading')).toBe('lazy');
    expect(el().querySelector('app-product-tile a')?.getAttribute('href')).toBe('/products/t1');
    // No identity, no score, no action on the tiles.
    expect(el().querySelector('app-product-tile')?.textContent).toContain('Documents verified');
    expect(el().querySelector('app-product-tile button')).toBeNull();

    expect(text).toContain('How it works');
    expect(text).toContain('Contact details are shared only after both sides agree the deal.');
    expect(text).toContain('No commission in the pilot');
    expect(el().querySelector('a[href="/legal/privacy"]')).not.toBeNull();
    expect(el().querySelector('a[href="/legal/terms"]')).not.toBeNull();
  });

  it('hides every section that has no data, and keeps the rest of the page', async () => {
    const { harness, http, el } = await start('/');
    flushDiscovery(http, { industries: [{ ...industries[1] }], popular: [], trending: [], recent: [] });
    harness.detectChanges();

    for (const id of ['industries-heading', 'popular-heading', 'trending-heading', 'recent-heading']) {
      expect(el().querySelector(`#${id}`)).toBeNull();
    }
    expect(el().querySelector('h1')).not.toBeNull();
    expect(el().textContent).toContain('How it works');
    expect(el().textContent).toContain('Ready to trade?');
  });

  it('shows skeletons while loading and Retry when a section fails', async () => {
    const { harness, http, el } = await start('/');
    harness.detectChanges();
    expect(el().querySelector('section[aria-labelledby="trending-heading"] [aria-busy="true"]')).not.toBeNull();

    http.expectOne(`${pub}/categories`).flush([]);
    http.expectOne(`${pub}/categories/popular`).flush([]);
    http.expectOne(`${pub}/products/trending`).flush('down', { status: 500, statusText: 'Server Error' });
    http.expectOne(`${pub}/products/recent`).flush([]);
    harness.detectChanges();

    const trending = el().querySelector('section[aria-labelledby="trending-heading"]') as HTMLElement;
    const retry = Array.from(trending.querySelectorAll('button')).find((b) => b.textContent?.includes('Retry'))!;
    retry.click();
    http.expectOne(`${pub}/products/trending`).flush([card('t1', 'Cumin seeds')]);
    harness.detectChanges();
    expect(el().querySelector('section[aria-labelledby="trending-heading"]')?.textContent).toContain('Cumin seeds');
  });

  it('sends the hero search to the browse page', async () => {
    const { harness, http, el, router } = await start('/');
    flushDiscovery(http, { industries: [], popular: [], trending: [], recent: [] });
    harness.detectChanges();

    const input = el().querySelector('form[role="search"] input') as HTMLInputElement;
    input.value = 'turmeric';
    input.dispatchEvent(new Event('input'));
    (el().querySelector('form[role="search"]') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await harness.fixture.whenStable();
    expect(router.url).toBe('/browse?q=turmeric');
  });
});

// ===================== Routing =====================

describe('public routing', () => {
  it('sends a signed-in user from "/" to Home, and an admin-only user to /admin', async () => {
    storeTestSession(['Buyer']);
    const buyer = await start('/');
    expect(buyer.router.url).toBe('/');
    expect(buyer.el().querySelector('app-landing-page')).toBeNull();
    expect(buyer.el().querySelector('app-home-page')).not.toBeNull();
    TestBed.resetTestingModule();

    localStorage.clear();
    storeTestSession(['Admin']);
    const admin = await start('/');
    expect(admin.router.url).toMatch(/^\/admin/);
    expect(admin.el().querySelector('app-landing-page')).toBeNull();
  });

  it('keeps signed-in pages protected from visitors', async () => {
    const { router } = await start('/deals');
    expect(router.url).toBe('/auth/login?returnUrl=%2Fdeals');
  });

  it('lets a visitor browse with no search, without scores', async () => {
    const { harness, http, el } = await start('/browse');
    const request = http.expectOne((r) => r.url === `${pub}/search/products`);
    expect(request.request.params.has('q')).toBe(false);
    request.flush({ items: [card('r1', 'Turmeric powder')], page: 1, pageSize: 12, totalCount: 1, hiddenByUnitCount: 0 });
    http.match(() => true).forEach((r) => r.flush([]));
    harness.detectChanges();

    expect(el().querySelector('h1')?.textContent).toContain('Browse products');
    expect(el().querySelector('main')?.classList).not.toContain('full-width');
    expect(el().querySelector('app-public-result-card')?.textContent).toContain('Turmeric powder');
    expect(el().querySelector('app-match-badge')).toBeNull();
    expect(el().textContent).toContain('Get started');
  });
});

// ===================== Sign in, then back to the product =====================

describe('request quote from the public product page', () => {
  it('asks a visitor to sign in, coming back to the product with the form open', async () => {
    const { harness, http, el } = await start('/products/p1');
    http.expectOne(`${pub}/products/p1`).flush(detail);
    harness.detectChanges();

    const signIn = Array.from(el().querySelectorAll('a')).find((a) => a.textContent?.includes('Sign in to request a quote'))!;
    expect(signIn.getAttribute('href')).toBe('/auth/login?returnUrl=%2Fproducts%2Fp1%3Fquote%3D1');
    const register = Array.from(el().querySelectorAll('a')).find((a) => a.textContent?.includes('Create a free account'))!;
    expect(register.getAttribute('href')).toBe('/auth/register?role=Buyer&returnUrl=%2Fproducts%2Fp1%3Fquote%3D1');
    // Visitors can't report (that needs an account).
    expect(el().textContent).not.toContain('Report');
  });

  it('opens the quote form for a Buyer coming back with ?quote=1, once', async () => {
    storeTestSession(['Buyer']);
    const { harness, http, router } = await start('/products/p1?quote=1');
    http.expectOne(`${api}/products/p1/public`).flush(detail);
    harness.detectChanges();
    await harness.fixture.whenStable();

    expect(document.querySelector('.cdk-overlay-container')?.textContent).toContain('Request a quote');
    expect(router.url).toBe('/products/p1');
  });

  it("doesn't open it for a seller-only user, who is told to add the Buyer role", async () => {
    storeTestSession(['Seller']);
    const { harness, http, el } = await start('/products/p1?quote=1');
    http.expectOne(`${api}/products/p1/public`).flush(detail);
    harness.detectChanges();

    expect(document.querySelector('.cdk-overlay-container app-request-quote-sheet')).toBeNull();
    expect(el().textContent).toContain('To request quotes, add the Buyer role');
    expect(el().querySelector('a[href="/browse"]')?.textContent).toContain('Browse products');
  });
});

// ===================== Home sections =====================

describe('Home discovery sections', () => {
  function render(roles: ('Buyer' | 'Seller')[]) {
    storeTestSession(roles);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(DiscoverySections);
    fixture.componentRef.setInput('order', 'home');
    fixture.detectChanges();
    flushDiscovery(TestBed.inject(HttpTestingController), { industries, popular, trending: [card('t1', 'Cumin seeds')], recent: [] });
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('links categories to Search for buyers, industries last', () => {
    const el = render(['Buyer']);
    expect(el.querySelector('section[aria-labelledby="popular-heading"] a')?.getAttribute('href')).toBe('/search?categoryId=spices');
    const headings = Array.from(el.querySelectorAll('h2')).map((h) => h.textContent?.trim());
    expect(headings).toEqual(['Popular categories', 'Trending products', 'Explore by industry']);
  });

  it('links categories to the browse for sellers, with read-only product tiles', () => {
    const el = render(['Seller']);
    expect(el.querySelector('section[aria-labelledby="industries-heading"] a')?.getAttribute('href')).toBe('/browse?categoryId=agri');
    expect(el.querySelector('app-product-tile')?.textContent).toContain('Cumin seeds');
    expect(el.textContent).not.toContain('Request quote');
  });
});
