import { HttpHeaders, HttpResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { convertToParamMap, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';

import { environment } from '../../environments/environment';
import { AdminVerificationDetail, AdminVerificationRow } from '../core/admin/admin.models';
import { DealDetail } from '../core/deals/deal.models';
import { fileNameFrom, formatFileSize } from '../core/files/download';
import { MyVerification } from '../core/profile/profile.models';
import { Unit } from '../core/reference/reference-data.service';
import { activeFilterCount, filtersFromParams, hasSearchInput } from '../core/search/search-filters';
import { EMPTY_FILTERS } from '../core/search/search.models';
import { searchParams } from '../core/search/search.service';
import { storeTestSession } from '../testing/session';
import { trustBadges } from '../shared/ui';
import { ADMIN_ROUTES } from './admin/admin.routes';
import { DealOutcomePanel } from './deals/deal-outcome';
import { SummaryPdfButton } from './deals/summary-pdf-button';
import { VerificationCard, documentFileProblem } from './profile/verification-card';
import { hiddenByUnitText, priceChipLabel } from './search/search-page';
import { unitOptionGroups } from './search/search-filters-form';

const api = environment.apiBaseUrl;

// ===================== Search units =====================

describe('search price unit', () => {
  const units: Unit[] = [
    { id: 'kg', name: 'Kilogram', symbol: 'kg', group: 'Mass' },
    { id: 'l', name: 'Litre', symbol: 'L', group: 'Volume' },
    { id: 't', name: 'Tonne', symbol: 't', group: 'Mass' },
    { id: 'box', name: 'Box', symbol: 'box', group: null },
  ];

  it('groups units by type, keeping API order, with no-conversion units last', () => {
    expect(unitOptionGroups(units).map((g) => [g.label, g.units.map((u) => u.id)])).toEqual([
      ['Weight', ['kg', 't']],
      ['Volume', ['l']],
      ['Other (no conversion)', ['box']],
    ]);
  });

  it('reads the unit from the URL and sends it to the API', () => {
    const filters = filtersFromParams(convertToParamMap({ q: 'rice', priceMin: '18', priceMax: '25', priceUnitId: 'kg' }));
    expect(filters.priceUnitId).toBe('kg');
    expect(searchParams(filters, 1).get('priceUnitId')).toBe('kg');
    expect(searchParams({ ...filters, priceUnitId: '' }, 1).has('priceUnitId')).toBe(false);
  });

  it('counts a unit as part of the price filter, but not as something to search for on its own', () => {
    expect(activeFilterCount({ ...EMPTY_FILTERS, priceUnitId: 'kg' })).toBe(1);
    expect(hasSearchInput({ ...EMPTY_FILTERS, priceUnitId: 'kg' })).toBe(false);
  });

  it('shows the unit in the price chip and words the hidden-results note', () => {
    expect(priceChipLabel(18, 25, 'kg')).toBe('Price ₹18 – ₹25 per kg');
    expect(priceChipLabel(null, 25, 'kg')).toBe('Price up to ₹25 per kg');
    expect(priceChipLabel(null, null, 'kg')).toBe('Price per kg');
    expect(priceChipLabel(18, null)).toBe('Price from ₹18');
    expect(hiddenByUnitText(0)).toBeNull();
    expect(hiddenByUnitText(1)).toBe('1 result hidden: different unit type');
    expect(hiddenByUnitText(2)).toBe('2 results hidden: different unit type');
  });
});

// ===================== Badges =====================

describe('trustBadges', () => {
  const none = { isEmailVerified: false, isGstinVerified: false, hasGstin: false, isDocumentsVerified: false };

  it('shows email, documents, then GST provided (or GSTIN verified)', () => {
    expect(trustBadges({ ...none, isEmailVerified: true, isDocumentsVerified: true, hasGstin: true }).map((b) => b.label)).toEqual([
      'Email verified',
      'Documents verified',
      'GST provided',
    ]);
    expect(trustBadges({ ...none, hasGstin: true, isGstinVerified: true }).map((b) => b.label)).toEqual(['GSTIN verified']);
  });

  it('says nothing about a missing GSTIN, and can leave out email', () => {
    expect(trustBadges(none)).toEqual([]);
    expect(trustBadges({ ...none, isEmailVerified: true }, { email: false })).toEqual([]);
  });
});

// ===================== Files =====================

describe('file helpers', () => {
  it('reads the file name from Content-Disposition, preferring filename*', () => {
    const response = (header: string) => new HttpResponse<Blob>({ headers: new HttpHeaders({ 'Content-Disposition': header }) });
    expect(fileNameFrom(response('attachment; filename=JodVyapar-Deal-JV-000123.pdf'), 'x.pdf')).toBe('JodVyapar-Deal-JV-000123.pdf');
    expect(fileNameFrom(response(`inline; filename="a.pdf"; filename*=UTF-8''%E0%A4%B0%E0%A4%BE%E0%A4%AE.pdf`), 'x.pdf')).toBe('राम.pdf');
    expect(fileNameFrom(new HttpResponse<Blob>(), 'fallback.pdf')).toBe('fallback.pdf');
  });

  it('formats sizes', () => {
    expect(formatFileSize(820 * 1024)).toBe('820 KB');
    expect(formatFileSize(1.4 * 1024 * 1024)).toBe('1.4 MB');
  });

  it('checks document type and size in the browser', () => {
    const file = (name: string, type: string, size = 1000) => new File([new Uint8Array(size)], name, { type });
    expect(documentFileProblem(file('land.pdf', 'application/pdf'), 5)).toBeNull();
    expect(documentFileProblem(file('photo.jpg', 'image/jpeg'), 5)).toBeNull();
    expect(documentFileProblem(file('aadhaar.gif', 'image/gif'), 5)).toBe('Please choose a PDF, JPG or PNG file.');
    expect(documentFileProblem(file('renamed.exe', 'application/pdf'), 5)).toBe('Please choose a PDF, JPG or PNG file.');
    expect(documentFileProblem(file('big.pdf', 'application/pdf', 1024 * 1024 + 1), 1)).toBe('The file must be 1 MB or smaller.');
  });
});

// ===================== Deal outcome and PDF =====================

function finalizedDeal(outcome: Partial<DealDetail['outcome']> = {}): DealDetail {
  return {
    id: 'd1',
    dealNumber: 'JV-000123',
    status: 'Finalized',
    myRole: 'Buyer',
    product: { productId: 'p1', title: 'Rice', categoryName: 'Grains', unitSymbol: 'kg', priceMin: 20, priceMax: 25, minOrderQty: 10, imageUrl: null },
    counterparty: {
      role: 'Seller',
      cityName: 'Pune',
      stateName: 'Maharashtra',
      isEmailVerified: true,
      isGstinVerified: false,
      memberSince: '2026-01-01T00:00:00Z',
      contact: null,
      hasGstin: true,
      isDocumentsVerified: true,
    },
    currentTerms: { quantity: 100, pricePerUnit: 22, quality: 'A', total: 2200, isBelowMoq: false },
    isMyTurn: false,
    expiresAt: null,
    deliveryStateName: 'Maharashtra',
    deliveryCityName: 'Pune',
    neededBy: null,
    counterCount: 0,
    countersLeft: 5,
    availableActions: [],
    offers: [],
    agreed: { quantity: 100, pricePerUnit: 22, quality: 'A', total: 2200, isBelowMoq: false },
    finalizedAt: '2026-11-20T10:00:00Z',
    closedAt: null,
    lastActivityAt: '2026-11-20T10:00:00Z',
    createdAt: '2026-11-19T10:00:00Z',
    outcome: { status: 'None', reason: null, setBy: null, isMine: false, setAt: null, canSet: true, ...outcome },
  };
}

describe('DealOutcomePanel', () => {
  function setup(deal: DealDetail) {
    localStorage.clear();
    storeTestSession(['Buyer']);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(DealOutcomePanel);
    fixture.componentRef.setInput('deal', deal);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement, http: TestBed.inject(HttpTestingController) };
  }

  it('asks whether the deal went through, with both actions and the "either party" note', () => {
    const { el } = setup(finalizedDeal());
    expect(el.textContent).toContain('Awaiting outcome');
    expect(el.textContent).toContain('Mark as completed');
    expect(el.textContent).toContain('Mark as fell through');
    expect(el.textContent).toContain('Either of you can update this');
  });

  it('marks the deal as completed and emits the updated deal', () => {
    const { fixture, el, http } = setup(finalizedDeal());
    const updated = vi.fn();
    fixture.componentInstance.updated.subscribe(updated);

    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Mark as completed'))!.click();

    const request = http.expectOne(`${api}/deals/d1/outcome`);
    expect(request.request.body).toEqual({ outcome: 'Completed', reason: null });
    const fresh = finalizedDeal({ status: 'Completed', setBy: 'Buyer', isMine: true });
    request.flush(fresh);
    expect(updated).toHaveBeenCalledWith(expect.objectContaining({ deal: expect.objectContaining({ outcome: fresh.outcome }) }));
  });

  it("shows who reported it and the reason, and offers only the other answer", () => {
    const { el } = setup(finalizedDeal({ status: 'FellThrough', reason: 'Delivery date missed.', setBy: 'Seller', isMine: false }));
    expect(el.textContent).toContain('Fell through');
    expect(el.textContent).toContain('The seller marked this deal as');
    expect(el.textContent).toContain('Delivery date missed.');
    expect(el.textContent).toContain('Mark as completed');
    expect(el.textContent).not.toContain('Mark as fell through');
  });

  it('shows the API field error (e.g. contact details in the reason)', () => {
    const { fixture, el, http } = setup(finalizedDeal());
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Mark as completed'))!.click();
    http
      .expectOne(`${api}/deals/d1/outcome`)
      .flush({ errors: { reason: ["Please don't include phone numbers."] } }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(el.textContent).toContain("Please don't include phone numbers.");
  });
});

describe('SummaryPdfButton', () => {
  it('downloads the PDF with the file name from the API', () => {
    localStorage.clear();
    storeTestSession(['Buyer']);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const createUrl = vi.fn(() => 'blob:pdf');
    const revoke = vi.fn();
    Object.assign(URL, { createObjectURL: createUrl, revokeObjectURL: revoke });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);

    const fixture = TestBed.createComponent(SummaryPdfButton);
    fixture.componentRef.setInput('dealId', 'd1');
    fixture.componentRef.setInput('dealNumber', 'JV-000123');
    fixture.detectChanges();
    (fixture.nativeElement as HTMLElement).querySelector('button')!.click();

    const request = TestBed.inject(HttpTestingController).expectOne(`${api}/deals/d1/summary.pdf`);
    expect(request.request.responseType).toBe('blob');
    request.flush(new Blob(['%PDF-'], { type: 'application/pdf' }), {
      headers: { 'Content-Disposition': 'attachment; filename=JodVyapar-Deal-JV-000123.pdf' },
    });

    expect(createUrl).toHaveBeenCalled();
    expect(click).toHaveBeenCalled();
    click.mockRestore();
  });
});

// ===================== Verification card =====================

function verification(overrides: Partial<MyVerification> = {}): MyVerification {
  return {
    status: 'None',
    rejectionReason: null,
    documents: [],
    documentTypes: [
      { key: 'LandRecord', label: 'Land record' },
      { key: 'FpoCertificate', label: 'FPO or cooperative certificate' },
    ],
    maxDocuments: 3,
    maxMegabytes: 5,
    hint: "Don't upload Aadhaar. Use one of the documents listed.",
    ...overrides,
  };
}

describe('VerificationCard', () => {
  function setup(data: MyVerification, businessType: string | null = null) {
    localStorage.clear();
    storeTestSession(['Seller']);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(VerificationCard);
    fixture.componentRef.setInput('businessType', businessType);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(`${api}/profile/me/documents`).flush(data);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement, http };
  }

  it('explains GST is optional, shows the Aadhaar hint and farmer guidance', () => {
    const { el } = setup(verification(), 'Farmer');
    expect(el.textContent).toContain('GSTIN is optional');
    expect(el.textContent).toContain("Don't upload Aadhaar");
    expect(el.textContent).toContain('land record or an FPO certificate');
    expect(el.textContent).toContain('Not verified');
  });

  it('shows the rejection reason and lets the user upload again', () => {
    const { el } = setup(verification({ status: 'Rejected', rejectionReason: 'The page is unreadable.' }));
    expect(el.textContent).toContain('The page is unreadable.');
    expect(el.textContent).toContain('Upload document');
  });

  it('hides the upload form once approved', () => {
    const { el } = setup(verification({ status: 'Approved' }));
    expect(el.textContent).toContain('Documents verified');
    expect(el.textContent).not.toContain('Upload document');
  });

  it('uploads the chosen file with its document type', () => {
    const { fixture, el, http } = setup(verification());
    const component = fixture.componentInstance as unknown as {
      documentType: { setValue(v: string): void };
      file: { set(f: File): void };
    };
    component.documentType.setValue('LandRecord');
    component.file.set(new File(['%PDF-'], 'land.pdf', { type: 'application/pdf' }));
    fixture.detectChanges();
    expect(el.textContent).toContain('land.pdf');

    el.querySelector<HTMLFormElement>('form.upload')!.dispatchEvent(new Event('submit'));

    const request = http.expectOne(`${api}/profile/me/documents`);
    expect(request.request.method).toBe('POST');
    const body = request.request.body as FormData;
    expect(body.get('documentType')).toBe('LandRecord');
    expect((body.get('file') as File).name).toBe('land.pdf');
    request.flush(verification({ status: 'Pending' }));
    fixture.detectChanges();
    expect(el.textContent).toContain('Under review');
  });

  it('asks for a file and a type before uploading', () => {
    const { fixture, el, http } = setup(verification());
    el.querySelector<HTMLFormElement>('form.upload')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(el.textContent).toContain('Please choose a file.');
    http.expectNone(`${api}/profile/me/documents`);
  });
});

// ===================== Admin verifications =====================

describe('Admin verifications', () => {
  const row: AdminVerificationRow = {
    userId: 'u1',
    fullName: 'Asha Patel',
    email: 'asha@example.com',
    companyName: 'Patel Farms',
    businessType: 'Farmer',
    cityName: 'Pune',
    stateName: 'Maharashtra',
    status: 'Pending',
    documentCount: 2,
    lastUploadedAt: '2026-11-20T10:00:00Z',
  };

  const detail: AdminVerificationDetail = {
    userId: 'u1',
    fullName: 'Asha Patel',
    email: 'asha@example.com',
    isEmailVerified: true,
    companyName: 'Patel Farms',
    businessType: 'Farmer',
    mobile: '9876543210',
    gstin: null,
    cityName: 'Pune',
    stateName: 'Maharashtra',
    memberSince: '2026-01-01T00:00:00Z',
    status: 'Pending',
    rejectionReason: null,
    documents: [
      {
        id: 'doc1',
        documentType: 'LandRecord',
        documentTypeLabel: 'Land record',
        originalFileName: 'land.png',
        contentType: 'image/png',
        sizeBytes: 2048,
        status: 'Pending',
        rejectionReason: null,
        reviewedAt: null,
        createdAt: '2026-11-20T10:00:00Z',
      },
    ],
  };

  async function setup(url: string) {
    localStorage.clear();
    storeTestSession(['Admin']);
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'admin', children: ADMIN_ROUTES }], withComponentInputBinding()), provideHttpClient(), provideHttpClientTesting()],
    });
    const harness = await RouterTestingHarness.create(url);
    return { harness, http: TestBed.inject(HttpTestingController), el: () => harness.routeNativeElement as HTMLElement };
  }

  it('lists the Pending queue by default', async () => {
    const { harness, http, el } = await setup('/admin/verifications');
    const request = http.expectOne((r) => r.url === `${api}/admin/verifications`);
    expect(request.request.params.get('status')).toBe('Pending');
    request.flush({ items: [row], page: 1, pageSize: 20, totalCount: 1 });
    harness.detectChanges();

    expect(el().textContent).toContain('Patel Farms');
    expect(el().textContent).toContain('Farmer or FPO');
    expect(el().querySelector('a[href="/admin/verifications/u1"]')).not.toBeNull();
  });

  it('shows a document inline, fetched with the admin token', async () => {
    Object.assign(URL, { createObjectURL: vi.fn(() => 'blob:doc'), revokeObjectURL: vi.fn() });
    const { harness, http, el } = await setup('/admin/verifications/u1');
    http.expectOne(`${api}/admin/verifications/u1`).flush(detail);
    harness.detectChanges();
    expect(el().textContent).toContain('Approve');
    expect(el().textContent).toContain('Reject');

    Array.from(el().querySelectorAll('button')).find((b) => b.textContent?.includes('Land record'))!.click();
    http.expectOne(`${api}/admin/verifications/u1/documents/doc1/file`).flush(new Blob(['png'], { type: 'image/png' }));
    harness.detectChanges();

    expect(el().querySelector('img.viewer')?.getAttribute('src')).toBe('blob:doc');
  });
});
