import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { environment } from '../../../environments/environment';
import { UserRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { storeTestSession } from '../../testing/session';
import { AppShell } from './app-shell';

describe('AppShell', () => {
  function setup(roles: UserRole[]) {
    localStorage.clear();
    storeTestSession(roles);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(AppShell);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    /** Link texts: the label only (no icon ligature, badge or screen-reader text). */
    const labels = (selector: string) =>
      Array.from(el.querySelectorAll(selector)).map((a) =>
        Array.from(a.childNodes)
          .filter((n) => n.nodeType === Node.TEXT_NODE || (n as Element).classList?.contains('tab-label'))
          .map((n) => n.textContent)
          .join('')
          .trim(),
      );
    return { fixture, el, labels, auth: TestBed.inject(AuthService) };
  }

  it('gives buyers Home, Search, Deals and Profile in both the top bar and the bottom tab bar', () => {
    const { labels } = setup(['Buyer']);
    expect(labels('.top-nav a')).toEqual(['Home', 'Search', 'Deals', 'Profile']);
    expect(labels('.tab-bar a')).toEqual(['Home', 'Search', 'Deals', 'Profile']);
  });

  it('gives seller-only users Home, Deals and Profile, with no Search', () => {
    const { labels } = setup(['Seller']);
    expect(labels('.top-nav a')).toEqual(['Home', 'Deals', 'Profile']);
    expect(labels('.tab-bar a')).toEqual(['Home', 'Deals', 'Profile']);
  });

  it('shows Search to Buyer + Seller users only in Buying mode', () => {
    const { fixture, labels, auth } = setup(['Buyer', 'Seller']);
    expect(labels('.tab-bar a')).toContain('Search');

    auth.setMode('Seller');
    fixture.detectChanges();

    expect(labels('.tab-bar a')).toEqual(['Home', 'Deals', 'Profile']);
    expect(labels('.top-nav a')).not.toContain('Search');
  });

  it('shows how many deals need the user on the Deals item', () => {
    const { fixture, el } = setup(['Buyer']);
    TestBed.inject(HttpTestingController).expectOne(`${environment.apiBaseUrl}/deals/attention-count`).flush({ count: 3 });
    fixture.detectChanges();

    const badge = el.querySelector('.tab-bar a[href="/deals"] .attention');
    expect(badge?.textContent?.trim()).toBe('3');
    expect(el.querySelector('.tab-bar a[href="/deals"]')?.textContent).toContain('3 need your action');
  });

  it('shows no badge when nothing needs the user', () => {
    const { fixture, el } = setup(['Buyer']);
    TestBed.inject(HttpTestingController).expectOne(`${environment.apiBaseUrl}/deals/attention-count`).flush({ count: 0 });
    fixture.detectChanges();

    expect(el.querySelector('.attention')).toBeNull();
  });

  it('links Deals to the deals page', () => {
    const { el } = setup(['Seller']);
    expect(el.querySelector('.tab-bar a[href="/deals"]')).not.toBeNull();
    expect(el.querySelector('a[href="/messages"]')).toBeNull();
  });

  it('adds Admin only for users who hold the Admin role', () => {
    expect(setup(['Buyer', 'Seller']).labels('.tab-bar a')).not.toContain('Admin');
  });

  it('gives Admin-only users just Admin and Profile, with no switcher and no deal polling', () => {
    const { el, labels } = setup(['Admin']);
    expect(labels('.top-nav a')).toEqual(['Admin', 'Profile']);
    expect(labels('.tab-bar a')).toEqual(['Admin', 'Profile']);
    expect(el.querySelector('.top-mode mat-button-toggle-group')).toBeNull();
    TestBed.inject(HttpTestingController).expectNone((r) => r.url.endsWith('/deals/attention-count'));
  });

  it('gives Admin + Seller users the Seller tabs plus Admin', () => {
    const { labels } = setup(['Admin', 'Seller']);
    expect(labels('.tab-bar a')).toEqual(['Home', 'Deals', 'Profile', 'Admin']);
  });

  it('gives Admin + Buyer users the Buyer tabs plus Admin', () => {
    const { labels } = setup(['Admin', 'Buyer']);
    expect(labels('.top-nav a')).toEqual(['Home', 'Search', 'Deals', 'Profile', 'Admin']);
  });

  it('shows the mode switcher only for Buyer + Seller users', () => {
    expect(setup(['Seller']).el.querySelector('.top-mode mat-button-toggle-group')).toBeNull();
    TestBed.resetTestingModule();
    expect(setup(['Buyer', 'Seller']).el.querySelector('.top-mode mat-button-toggle-group')).not.toBeNull();
  });
});
