import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { vi } from 'vitest';

import { environment } from '../../../environments/environment';
import { UserRole } from '../../core/auth/auth.models';
import { changedTerms, formatUnitPrice, timeLeft, totalOf } from '../../core/deals/deal-format';
import { DealDetail, DealOffer, DealSummary, QuoteProduct } from '../../core/deals/deal.models';
import { pollWhileVisible } from '../../core/polling/poll-while-visible';
import { storeTestSession } from '../../testing/session';
import { DealPage } from './deal-page';
import { DealsPage } from './deals-page';
import { RequestQuoteButton, RequestQuoteSheet } from './request-quote';

const api = environment.apiBaseUrl;
const HOUR = 3_600_000;

function offer(overrides: Partial<DealOffer> = {}): DealOffer {
  return {
    id: 'o1',
    sequence: 1,
    offeredBy: 'Buyer',
    isMine: false,
    quantity: 100,
    pricePerUnit: 120,
    quality: 'Grade A',
    note: null,
    isBelowMoq: false,
    status: 'Pending',
    expiresAt: new Date(Date.now() + 50 * HOUR).toISOString(),
    createdAt: '2026-11-18T10:00:00Z',
    ...overrides,
  };
}

/** A deal seen by the seller, whose turn it is, after the buyer's request. */
function deal(overrides: Partial<DealDetail> = {}): DealDetail {
  const first = offer();
  return {
    id: 'd1',
    dealNumber: 'JV-000123',
    status: 'Open',
    myRole: 'Seller',
    product: {
      productId: 'p1',
      title: 'Combed cotton yarn',
      categoryName: 'Textiles › Yarn',
      unitSymbol: 'kg',
      priceMin: 100,
      priceMax: 150,
      minOrderQty: 50,
      imageUrl: null,
    },
    counterparty: {
      role: 'Buyer',
      cityName: 'Pune',
      stateName: 'Maharashtra',
      isEmailVerified: true,
      isGstinVerified: false,
      memberSince: '2026-03-01T00:00:00Z',
      contact: null,
      hasGstin: false,
      isDocumentsVerified: false,
    },
    currentTerms: { quantity: 100, pricePerUnit: 120, quality: 'Grade A', total: 12000, isBelowMoq: false },
    isMyTurn: true,
    expiresAt: first.expiresAt,
    deliveryStateName: 'Maharashtra',
    deliveryCityName: 'Pune',
    neededBy: null,
    counterCount: 0,
    countersLeft: 5,
    availableActions: ['accept', 'counter', 'decline'],
    offers: [first],
    agreed: null,
    finalizedAt: null,
    closedAt: null,
    lastActivityAt: '2026-11-18T10:00:00Z',
    createdAt: '2026-11-18T10:00:00Z',
    outcome: { status: 'None', reason: null, setBy: null, isMine: false, setAt: null, canSet: false },
    ...overrides,
  };
}

const finalized = deal({
  status: 'Finalized',
  isMyTurn: false,
  expiresAt: null,
  availableActions: [],
  agreed: { quantity: 100, pricePerUnit: 120, quality: 'Grade A', total: 12000, isBelowMoq: false },
  offers: [offer({ status: 'Accepted' })],
  finalizedAt: '2026-11-18T12:00:00Z',
  lastActivityAt: '2026-11-18T12:00:00Z',
  outcome: { status: 'None', reason: null, setBy: null, isMine: false, setAt: null, canSet: true },
  counterparty: {
    ...deal().counterparty,
    contact: {
      fullName: 'Rakesh Shah',
      companyName: 'Shah Textiles',
      mobile: '9876500000',
      email: 'rakesh@example.com',
      gstin: '24ABCDE1234F1Z5',
      cityName: 'Surat',
      stateName: 'Gujarat',
    },
  },
});

function buttonNamed(el: HTMLElement, name: string): HTMLButtonElement | undefined {
  return Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim().startsWith(name));
}

function answerConfirm(answer: boolean) {
  return vi.spyOn(TestBed.inject(MatDialog), 'open').mockReturnValue({ afterClosed: () => of(answer) } as never);
}

// ===================== Helpers =====================

describe('deal helpers', () => {
  it('shows time left in days and hours, hours and minutes, or nothing once passed', () => {
    const now = Date.parse('2026-11-18T00:00:00Z');
    expect(timeLeft(new Date(now + 52 * HOUR).toISOString(), now)).toBe('2d 4h');
    expect(timeLeft(new Date(now + 3 * HOUR + 20 * 60_000).toISOString(), now)).toBe('3h 20m');
    expect(timeLeft(new Date(now + 30_000).toISOString(), now)).toBe('under a minute');
    expect(timeLeft(new Date(now - 1).toISOString(), now)).toBeNull();
    expect(timeLeft(null, now)).toBeNull();
  });

  it('formats prices and totals, including an open price', () => {
    expect(formatUnitPrice(135, 'kg')).toBe('₹135 / kg');
    expect(formatUnitPrice(null, 'kg')).toBe('Price open');
    expect(totalOf(120, 135.5)).toBe(16260);
    expect(totalOf(120, null)).toBeNull();
  });

  it('finds which terms changed from the previous offer', () => {
    const before = offer();
    const after = offer({ sequence: 2, quantity: 120, pricePerUnit: 120, quality: 'Grade A ' });
    expect([...changedTerms(after, before)]).toEqual(['quantity']);
    expect(changedTerms(before, undefined).size).toBe(0);
  });
});

describe('pollWhileVisible', () => {
  afterEach(() => {
    vi.useRealTimers();
    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'visible' });
  });

  it('ticks on the interval while visible, stops while hidden, and ticks at once when visible again', () => {
    vi.useFakeTimers();
    const ticks: number[] = [];
    const subscription = TestBed.runInInjectionContext(() => pollWhileVisible(1000)).subscribe((t) => ticks.push(t));

    vi.advanceTimersByTime(999);
    expect(ticks.length).toBe(0);
    vi.advanceTimersByTime(1);
    expect(ticks.length).toBe(1);

    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' });
    document.dispatchEvent(new Event('visibilitychange'));
    vi.advanceTimersByTime(5000);
    expect(ticks.length).toBe(1);

    Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'visible' });
    document.dispatchEvent(new Event('visibilitychange'));
    vi.advanceTimersByTime(0);
    expect(ticks.length).toBe(2);
    subscription.unsubscribe();
  });
});

// ===================== Deal page =====================

describe('DealPage', () => {
  async function setup(detail: DealDetail, roles: UserRole[] = ['Seller']) {
    localStorage.clear();
    storeTestSession(roles);
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'deals/:id', component: DealPage }], withComponentInputBinding()), provideHttpClient(), provideHttpClientTesting()],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/deals/d1', DealPage);
    TestBed.tick();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(`${api}/deals/d1`).flush(detail);
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    const settle = async () => {
      TestBed.tick();
      await harness.fixture.whenStable();
      harness.detectChanges();
    };
    return { harness, http, el, settle };
  }

  it('offers Accept, Counter and Decline when it is my turn, and keeps the other party anonymous', async () => {
    const { el } = await setup(deal());

    expect(el.querySelector('h1')?.textContent).toContain('Combed cotton yarn');
    expect(el.textContent).toContain('JV-000123');
    expect(el.textContent).toContain('Buyer in Pune, Maharashtra');
    expect(el.textContent).toContain('Latest offer from the buyer');
    expect(el.textContent).toContain('Expires in');
    expect(buttonNamed(el, 'Accept')).toBeDefined();
    expect(buttonNamed(el, 'Counter')).toBeDefined();
    expect(buttonNamed(el, 'Decline')).toBeDefined();
    expect(buttonNamed(el, 'Cancel deal')).toBeUndefined();
    expect(el.querySelector('app-contact-details-card')).toBeNull();
    expect(el.querySelector('a[href^="tel:"]')).toBeNull();
  });

  it('shows who we are waiting for, and only Cancel, after my own offer', async () => {
    const mine = deal({
      myRole: 'Buyer',
      isMyTurn: false,
      availableActions: ['cancel'],
      counterparty: { ...deal().counterparty, role: 'Seller' },
      offers: [offer({ isMine: true })],
    });
    const { el } = await setup(mine, ['Buyer']);

    expect(el.textContent).toContain('Your latest offer');
    expect(el.textContent).toContain('Waiting for the seller to reply.');
    expect(buttonNamed(el, 'Cancel deal')).toBeDefined();
    expect(buttonNamed(el, 'Accept')).toBeUndefined();
    expect(buttonNamed(el, 'Counter')).toBeUndefined();
  });

  it('asks the seller to name a price when the buyer left it open', async () => {
    const open = deal({
      currentTerms: { quantity: 100, pricePerUnit: null, quality: 'Grade A', total: null, isBelowMoq: false },
      availableActions: ['counter', 'decline'],
      offers: [offer({ pricePerUnit: null })],
    });
    const { el } = await setup(open);

    expect(el.textContent).toContain('Price open');
    expect(el.textContent).toContain('The buyer asked for your price.');
    expect(buttonNamed(el, 'Accept')).toBeUndefined();
  });

  it('accepts after confirmation, then shows the agreed terms and contact details', async () => {
    const { el, http, harness } = await setup(deal());
    const dialog = answerConfirm(true);

    el.querySelector<HTMLElement>('app-primary-button button')!.click();
    expect(dialog).toHaveBeenCalled();
    http.expectOne({ method: 'POST', url: `${api}/deals/d1/accept` }).flush(finalized);
    harness.detectChanges();

    expect(el.textContent).toContain('Deal finalized');
    expect(el.textContent).toContain('Rakesh Shah');
    expect(el.textContent).toContain('Shah Textiles');
    expect(el.querySelector('a[href="tel:+919876500000"]')).not.toBeNull();
    expect(el.querySelector('a[href="mailto:rakesh@example.com"]')).not.toBeNull();
    expect(buttonNamed(el, 'Accept')).toBeUndefined();
  });

  it('does nothing when the confirmation is cancelled', async () => {
    const { el, http } = await setup(deal());
    answerConfirm(false);

    buttonNamed(el, 'Decline')!.click();

    http.expectNone(`${api}/deals/d1/decline`);
  });

  it('reloads with the reason when the other party moved first (409)', async () => {
    const { el, http, harness } = await setup(deal());
    answerConfirm(true);

    buttonNamed(el, 'Decline')!.click();
    http
      .expectOne(`${api}/deals/d1/decline`)
      .flush({ title: 'This action isn’t available.', detail: 'The latest offer has expired, so the deal is now closed.', code: 'OFFER_EXPIRED' }, { status: 409, statusText: 'Conflict' });
    http.expectOne(`${api}/deals/d1`).flush(deal({ status: 'Expired', isMyTurn: false, availableActions: [], expiresAt: null, offers: [offer({ status: 'Expired' })] }));
    harness.detectChanges();

    expect(el.textContent).toContain('The latest offer has expired');
    expect(el.textContent).toContain('Deal expired');
  });

  it('counters with the terms prefilled and sends only quantity, price, quality and note', async () => {
    const { el, http, harness, settle } = await setup(deal());

    buttonNamed(el, 'Counter')!.click();
    await settle();
    const inputs = el.querySelectorAll<HTMLInputElement>('app-counter-form input');
    expect(inputs[0].value).toBe('100');
    expect(inputs[1].value).toBe('120');
    expect(el.textContent).toContain('5 counter-offers left');

    inputs[1].value = '135';
    inputs[1].dispatchEvent(new Event('input'));
    harness.detectChanges();
    expect(el.textContent).toContain('₹13,500');
    el.querySelector<HTMLFormElement>('app-counter-form form')!.dispatchEvent(new Event('submit'));

    const request = http.expectOne({ method: 'POST', url: `${api}/deals/d1/counter` });
    expect(request.request.body).toEqual({ quantity: 100, price: 135, quality: 'Grade A', note: null });
  });

  it('highlights the terms that changed in the history', async () => {
    const history = deal({
      offers: [offer({ status: 'Superseded' }), offer({ id: 'o2', sequence: 2, offeredBy: 'Seller', isMine: true, pricePerUnit: 140, status: 'Superseded' }), offer({ id: 'o3', sequence: 3 })],
    });
    const { el } = await setup(history);

    const entries = el.querySelectorAll('app-offer-timeline .entry');
    expect(entries.length).toBe(3);
    expect(entries[1].textContent).toContain('Counter-offer 1');
    expect(entries[1].textContent).toContain('by you');
    expect(entries[1].querySelectorAll('.changed').length).toBe(1);
    expect(entries[1].textContent).toContain('(changed)');
  });

  it('shows a friendly not-found state for deals the user is not part of', async () => {
    localStorage.clear();
    storeTestSession(['Buyer']);
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'deals/:id', component: DealPage }], withComponentInputBinding()), provideHttpClient(), provideHttpClientTesting()],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/deals/d1', DealPage);
    TestBed.tick();
    TestBed.inject(HttpTestingController).expectOne(`${api}/deals/d1`).flush({}, { status: 404, statusText: 'Not Found' });
    harness.detectChanges();

    expect((harness.routeNativeElement as HTMLElement).textContent).toContain('Deal not found');
  });
});

// ===================== Deals list =====================

describe('DealsPage', () => {
  async function setup(url = '/deals') {
    localStorage.clear();
    storeTestSession(['Buyer']);
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'deals', component: DealsPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url, DealsPage);
    TestBed.tick();
    return { harness, http: TestBed.inject(HttpTestingController), el: harness.routeNativeElement as HTMLElement };
  }

  const summary: DealSummary = {
    ...deal({ myRole: 'Buyer', isMyTurn: true, counterparty: { ...deal().counterparty, role: 'Seller' } }),
    outcome: 'None',
  };

  it('starts on "Needs my action" and shows each deal anonymously with its terms and time left', async () => {
    const { http, el, harness } = await setup();

    const request = http.expectOne((r) => r.url === `${api}/deals` && r.params.get('bucket') === 'needsMyAction');
    request.flush({ items: [summary], page: 1, pageSize: 12, totalCount: 1 });
    harness.detectChanges();

    const card = el.querySelector('app-deal-card');
    expect(card?.textContent).toContain('JV-000123');
    expect(card?.textContent).toContain('You are the buyer');
    expect(card?.textContent).toContain('Seller in Pune, Maharashtra');
    expect(card?.textContent).toContain('₹12,000');
    expect(card?.textContent).toContain('Your move');
    expect(card?.textContent).toContain('Expires in');
    expect(card?.querySelector('a[href="/deals/d1"]')).not.toBeNull();
  });

  it('reads the segment from the URL and shows its empty state', async () => {
    const { http, el, harness } = await setup('/deals?bucket=finalized');

    http.expectOne((r) => r.url === `${api}/deals` && r.params.get('bucket') === 'finalized').flush({ items: [], page: 1, pageSize: 12, totalCount: 0 });
    harness.detectChanges();

    expect(el.textContent).toContain('No finalized deals yet');
  });

  it('switches segments through the URL', async () => {
    const { http, el, harness } = await setup();
    http.expectOne((r) => r.url === `${api}/deals`).flush({ items: [], page: 1, pageSize: 12, totalCount: 0 });
    harness.detectChanges();

    Array.from(el.querySelectorAll<HTMLButtonElement>('mat-button-toggle button')).find((b) => b.textContent?.includes('Declined and expired'))!.click();
    await harness.fixture.whenStable();
    TestBed.tick();

    expect(TestBed.inject(Router).url).toBe('/deals?bucket=closed');
    http.expectOne((r) => r.url === `${api}/deals` && r.params.get('bucket') === 'closed');
  });
});

// ===================== Request a quote =====================

describe('RequestQuoteSheet', () => {
  const product: QuoteProduct = { id: 'p1', title: 'Combed cotton yarn', unitSymbol: 'kg', priceMin: 100, priceMax: 150, minOrderQty: 50 };

  function setup() {
    localStorage.clear();
    storeTestSession(['Buyer']);
    const close = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MAT_DIALOG_DATA, useValue: product },
        { provide: MatDialogRef, useValue: { close } },
      ],
    });
    const fixture = TestBed.createComponent(RequestQuoteSheet);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(`${api}/profile/me`).flush({ id: 'user-1', company: { stateId: 's1', cityId: 'c1' } });
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const type = (label: string, value: string) => {
      const field = Array.from(el.querySelectorAll('mat-form-field')).find((f) => f.textContent?.includes(label));
      const input = field!.querySelector('input')!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    return { fixture, el, http, close, type };
  }

  it('shows the live total and a below-minimum-order notice', () => {
    const { el, type } = setup();

    type('Quantity (kg)', '20');
    type('Target price', '110');

    expect(el.textContent).toContain('Estimated total ₹2,200');
    expect(el.textContent).toContain('Below the minimum order of 50 kg');
    expect(el.textContent).toContain("Please don't include contact details");
  });

  it('sends the request with the profile location and closes with the result', () => {
    const { el, http, close, type, fixture } = setup();

    type('Quantity (kg)', '100');
    type('Quality or specification', ' 40s combed ');
    el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    const request = http.expectOne({ method: 'POST', url: `${api}/deals` });
    expect(request.request.body).toEqual({
      productId: 'p1',
      quantity: 100,
      targetPrice: null,
      quality: '40s combed',
      note: null,
      deliveryStateId: 's1',
      deliveryCityId: 'c1',
      neededBy: null,
    });
    const result = { existing: false, deal: deal() };
    request.flush(result);
    expect(close).toHaveBeenCalledWith(result);
  });

  it('puts contact-details errors on the field', () => {
    const { el, http, type, fixture } = setup();
    type('Quantity (kg)', '100');
    type('Quality or specification', 'call 98765 43210');
    el.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));

    http
      .expectOne(`${api}/deals`)
      .flush({ errors: { quality: ["Please don't include contact details. They are shared after the deal is finalized."] } }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el.textContent).toContain("Please don't include contact details. They are shared after the deal is finalized.");
  });
});

describe('RequestQuoteButton', () => {
  const product: QuoteProduct = { id: 'p1', title: 'Yarn', unitSymbol: 'kg', priceMin: 100, priceMax: null, minOrderQty: 50 };

  function setup(roles: UserRole[]) {
    localStorage.clear();
    storeTestSession(roles);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(RequestQuoteButton);
    fixture.componentRef.setInput('product', product);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('is hidden for users without the Buyer role', () => {
    expect(setup(['Seller']).el.querySelector('button')).toBeNull();
  });

  it('opens the existing deal with a short message', () => {
    const { el } = setup(['Buyer']);
    Object.defineProperty(window, 'matchMedia', { configurable: true, value: () => ({ matches: true }) });
    vi.spyOn(TestBed.inject(MatDialog), 'open').mockReturnValue({ afterClosed: () => of({ existing: true, deal: deal() }) } as never);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    el.querySelector('button')!.click();

    expect(navigate).toHaveBeenCalledWith(['/deals', 'd1'], {
      state: { notice: 'You already have an open deal for this product, so we opened it.' },
    });
  });
});
