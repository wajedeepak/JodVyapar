import { DestroyRef, Injectable, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Meta } from '@angular/platform-browser';
import { ActivatedRouteSnapshot, NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';

export const DEFAULT_DESCRIPTION =
  'JodVyapar is a B2B marketplace for India: find products from verified businesses, request quotes and agree a deal. ' +
  'Contact details are shared only after both sides agree.';

/**
 * The meta description of each page (the title comes from the route's `title` or the page itself). A route sets
 * `data: { description }`; pages with their own content (a product) call {@link setDescription}. There is no
 * server-side rendering, so crawlers that don't run JavaScript only see the defaults in index.html.
 */
@Injectable({ providedIn: 'root' })
export class SeoService {
  private readonly meta = inject(Meta);
  private readonly router = inject(Router);

  /** Called once by the root component: after each navigation, the deepest route's description (or the default). */
  watchRoutes(destroyRef: DestroyRef): void {
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(destroyRef),
      )
      .subscribe(() => this.setDescription(descriptionOf(this.router.routerState.snapshot.root)));
  }

  setDescription(description: string | null | undefined): void {
    this.meta.updateTag({ name: 'description', content: description?.trim() || DEFAULT_DESCRIPTION });
  }
}

function descriptionOf(route: ActivatedRouteSnapshot): string | undefined {
  let found: string | undefined;
  for (let current: ActivatedRouteSnapshot | null = route; current; current = current.firstChild) {
    found = (current.data['description'] as string | undefined) ?? found;
  }
  return found;
}
