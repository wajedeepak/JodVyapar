import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';

import { storeTestSession } from '../../testing/session';
import { marketplaceHomeGuard, roleGuard } from './auth.guards';
import { AuthService } from './auth.service';

describe('roleGuard', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient()] });
  });

  function run(...roles: Parameters<typeof roleGuard>) {
    const state = { url: '/products/new' } as RouterStateSnapshot;
    return TestBed.runInInjectionContext(() => roleGuard(...roles)({} as ActivatedRouteSnapshot, state));
  }

  it('lets users through on a held role', () => {
    storeTestSession(['Seller']);
    expect(run('Seller')).toBe(true);
  });

  it('checks held roles, not the active mode', () => {
    storeTestSession(['Buyer', 'Seller']);
    TestBed.inject(AuthService).setMode('Buyer');
    expect(run('Seller')).toBe(true);
  });

  it('sends users without the role to the 403 page', () => {
    storeTestSession(['Buyer']);
    const result = run('Seller') as UrlTree;
    expect(TestBed.inject(Router).serializeUrl(result)).toBe('/forbidden');
  });

  it('sends Admin-only users to /admin instead of the 403 page', () => {
    storeTestSession(['Admin']);
    const router = TestBed.inject(Router);
    expect(router.serializeUrl(run('Buyer') as UrlTree)).toBe('/admin');
    expect(router.serializeUrl(run('Buyer', 'Seller') as UrlTree)).toBe('/admin');
  });

  it('sends non-admins away from the admin area to the 403 page', () => {
    storeTestSession(['Buyer', 'Seller']);
    expect(TestBed.inject(Router).serializeUrl(run('Admin') as UrlTree)).toBe('/forbidden');
  });

  it('lets Admin + Buyer users into both the admin area and buyer pages', () => {
    storeTestSession(['Admin', 'Buyer']);
    expect(run('Admin')).toBe(true);
    expect(run('Buyer')).toBe(true);
    expect(TestBed.inject(Router).serializeUrl(run('Seller') as UrlTree)).toBe('/forbidden');
  });

  it('sends signed-out users to login with a return URL', () => {
    const result = run('Seller') as UrlTree;
    expect(TestBed.inject(Router).serializeUrl(result)).toBe('/auth/login?returnUrl=%2Fproducts%2Fnew');
  });
});

describe('marketplaceHomeGuard', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient()] });
  });

  function run() {
    return TestBed.runInInjectionContext(() => marketplaceHomeGuard({} as ActivatedRouteSnapshot, { url: '/' } as RouterStateSnapshot));
  }

  it('sends Admin-only users from Home to /admin', () => {
    storeTestSession(['Admin']);
    expect(TestBed.inject(Router).serializeUrl(run() as UrlTree)).toBe('/admin');
  });

  it('keeps Home for marketplace users', () => {
    storeTestSession(['Seller']);
    expect(run()).toBe(true);
  });

  it('keeps Home for admins who also buy or sell', () => {
    storeTestSession(['Admin', 'Buyer']);
    expect(run()).toBe(true);
  });
});
