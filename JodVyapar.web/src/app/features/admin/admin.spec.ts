import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../../environments/environment';
import { AdminReportRow } from '../../core/admin/admin.models';
import { storeTestSession } from '../../testing/session';
import { ADMIN_ROUTES } from './admin.routes';

const api = `${environment.apiBaseUrl}/admin`;

function report(overrides: Partial<AdminReportRow> = {}): AdminReportRow {
  return {
    id: 'r1',
    targetType: 'Product',
    targetId: 'p1',
    targetLabel: 'Combed cotton yarn',
    reason: 'ContactDetails',
    details: 'Phone number in the description',
    status: 'Open',
    reporter: { id: 'u2', fullName: 'Ravi Kumar', companyName: 'Kumar Traders' },
    createdAt: '2026-11-20T10:00:00Z',
    ...overrides,
  };
}

describe('Admin area', () => {
  async function setup(url: string) {
    localStorage.clear();
    storeTestSession(['Admin']);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'admin', children: ADMIN_ROUTES }], withComponentInputBinding()),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    const harness = await RouterTestingHarness.create(url);
    return { harness, http: TestBed.inject(HttpTestingController), el: () => harness.routeNativeElement as HTMLElement };
  }

  it('opens the Overview by default', async () => {
    const { harness } = await setup('/admin');
    expect(TestBed.inject(Router).url).toBe('/admin/overview');
    expect(harness.routeNativeElement?.textContent).toContain('Overview');
  });

  it('lists Open reports by default and links each to its detail page', async () => {
    const { harness, http, el } = await setup('/admin/reports');
    const req = http.expectOne((r) => r.url === `${api}/reports`);
    expect(req.request.params.get('status')).toBe('Open');
    req.flush({ items: [report()], page: 1, pageSize: 20, totalCount: 1 });
    harness.detectChanges();

    expect(el().textContent).toContain('1 report');
    expect(el().textContent).toContain('Shares contact details');
    expect(el().querySelector('a[href="/admin/reports/r1"]')).not.toBeNull();
  });

  it('keeps the status filter in the URL and asks for every status with "All"', async () => {
    const { harness, http } = await setup('/admin/reports?status=all');
    const req = http.expectOne((r) => r.url === `${api}/reports`);
    expect(req.request.params.has('status')).toBe(false);
    req.flush({ items: [], page: 1, pageSize: 20, totalCount: 0 });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('No reports here');
  });

  it('shows an error with Retry when the list fails', async () => {
    const { harness, http, el } = await setup('/admin/reports');
    http.expectOne((r) => r.url === `${api}/reports`).flush({ title: 'Server error' }, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();

    const retry = Array.from(el().querySelectorAll('button')).find((b) => b.textContent?.includes('Retry'));
    retry!.click();
    http.expectOne((r) => r.url === `${api}/reports`).flush({ items: [report()], page: 1, pageSize: 20, totalCount: 1 });
    harness.detectChanges();
    expect(el().textContent).toContain('Combed cotton yarn');
  });

  it('shows the audit log read-only', async () => {
    const { harness, http, el } = await setup('/admin/audit-log');
    http.expectOne((r) => r.url === `${api}/audit-log`).flush({
      items: [
        {
          id: 'a1',
          adminUserId: 'admin-1',
          adminName: 'Asha Patel',
          action: 'HideProduct',
          targetType: 'Product',
          targetId: 'p1',
          details: 'Contact details in title',
          createdAt: '2026-11-20T10:00:00Z',
        },
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
    });
    harness.detectChanges();
    expect(el().textContent).toContain('Hid product');
    expect(el().querySelector('a[href="/admin/products/p1"]')).not.toBeNull();
    expect(el().querySelector('form, input')).toBeNull();
  });
});
