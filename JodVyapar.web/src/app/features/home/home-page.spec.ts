import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';

import { environment } from '../../../environments/environment';
import { UserRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { storeTestSession } from '../../testing/session';
import { HomePage } from './home-page';

describe('HomePage', () => {
  function setup(roles: UserRole[]) {
    localStorage.clear();
    storeTestSession(roles);
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(HomePage);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const cards = () =>
      Array.from(el.querySelectorAll('.action-card')).map((a) => ({
        title: a.querySelector('.title')?.textContent?.trim(),
        href: a.getAttribute('href'),
      }));
    return { fixture, el, cards, auth: TestBed.inject(AuthService) };
  }

  it('greets the user by first name', () => {
    expect(setup(['Buyer']).el.querySelector('h1')?.textContent).toContain('Asha');
  });

  it('shows the search bar and no action cards in Buying mode', () => {
    const { el, cards } = setup(['Buyer']);
    expect(el.querySelector('form[role="search"] input')).not.toBeNull();
    expect(cards()).toEqual([]);
  });

  it('lists deals needing the user in both modes, with a link to all deals', () => {
    const { fixture, el } = setup(['Buyer']);
    const http = TestBed.inject(HttpTestingController);
    const api = environment.apiBaseUrl;
    TestBed.tick();

    const list = http.expectOne((r) => r.url === `${api}/deals` && r.params.get('bucket') === 'needsMyAction');
    expect(list.request.params.get('pageSize')).toBe('3');
    list.flush({ items: [], page: 1, pageSize: 3, totalCount: 0 });
    fixture.detectChanges();

    expect(el.querySelector('#home-deals-heading')?.textContent).toContain('Deals needing your action');
    expect(el.textContent).toContain('Nothing needs your action right now.');
    expect(el.querySelector('a[href="/deals"]')).not.toBeNull();
  });

  it('searches from Home by opening Search with the typed text', async () => {
    const { fixture, el } = setup(['Buyer']);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const input = el.querySelector<HTMLInputElement>('form[role="search"] input')!;
    input.value = ' cotton yarn ';
    input.dispatchEvent(new Event('input'));
    el.querySelector<HTMLFormElement>('form[role="search"]')!.dispatchEvent(new Event('submit', { cancelable: true }));
    fixture.detectChanges();

    expect(navigate).toHaveBeenCalledWith(['/search'], { queryParams: { q: 'cotton yarn' } });
  });

  it('shows Add a product and My products in Selling mode, with no search bar', () => {
    const { el, cards } = setup(['Seller']);
    expect(cards()).toEqual([
      { title: 'Add a product', href: '/products/new' },
      { title: 'My products', href: '/my/products' },
    ]);
    expect(el.querySelector('form[role="search"]')).toBeNull();
  });

  it('follows the mode switch for Buyer + Seller users, with no add-role prompt', () => {
    const { fixture, el, cards, auth } = setup(['Buyer', 'Seller']);
    expect(el.querySelector('form[role="search"]')).not.toBeNull();
    expect(el.querySelector('#prompt-heading')).toBeNull();

    auth.setMode('Seller');
    fixture.detectChanges();

    expect(cards()[0].title).toBe('Add a product');
    expect(el.querySelector('form[role="search"]')).toBeNull();
  });

  it('offers the missing role to single-role users', () => {
    const { el } = setup(['Buyer']);
    expect(el.querySelector('#prompt-heading')?.textContent).toContain('Selling too?');
    expect(el.querySelector('app-primary-button')?.textContent).toContain('Add Seller role');
  });

  it('shows how many products are live in Selling mode only', () => {
    const { fixture, el, auth } = setup(['Buyer', 'Seller']);
    const http = TestBed.inject(HttpTestingController);
    const api = environment.apiBaseUrl;

    TestBed.tick();
    http.expectNone((r) => r.url.startsWith(`${api}/products/mine`));

    auth.setMode('Seller');
    TestBed.tick();
    const count = http.expectOne((r) => r.url === `${api}/products/mine`);
    expect(count.request.params.get('status')).toBe('Active');
    count.flush({ items: [], page: 1, pageSize: 1, totalCount: 2 });
    fixture.detectChanges();
    expect(el.querySelector('.count')?.textContent).toContain('2 active');
  });

  it('hides the count when it cannot be loaded', () => {
    const { fixture, el } = setup(['Seller']);
    TestBed.tick();
    TestBed.inject(HttpTestingController)
      .expectOne((r) => r.url.endsWith('/products/mine'))
      .flush({}, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(el.querySelector('.count')).toBeNull();
  });

  it('points Admin-only accounts to the admin page and profile instead of mode cards', () => {
    const { el, cards } = setup(['Admin']);
    expect(cards()).toEqual([]);
    expect(el.querySelector('a[href="/admin"]')).not.toBeNull();
    expect(el.querySelector('a[href="/profile"]')).not.toBeNull();
  });
});
