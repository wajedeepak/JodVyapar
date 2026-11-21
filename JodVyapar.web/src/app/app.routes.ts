import { Routes } from '@angular/router';

import { authGuard, roleGuard, unsavedChangesGuard } from './core/auth/auth.guards';
import type { ComingSoonData } from './features/placeholders/coming-soon-page';

/** Route data for the shared "Coming soon" placeholder page. */
function comingSoon(data: ComingSoonData) {
  return {
    data,
    loadComponent: () => import('./features/placeholders/coming-soon-page').then((m) => m.ComingSoonPage),
  };
}

export const routes: Routes = [
  {
    // Full-screen sign-in pages (each uses AuthLayout).
    path: 'auth',
    loadChildren: () => import('./features/auth/auth.routes').then((m) => m.AUTH_ROUTES),
  },
  {
    path: 'legal',
    loadComponent: () => import('./layout/public-layout/public-layout').then((m) => m.PublicLayout),
    loadChildren: () => import('./features/legal/legal.routes').then((m) => m.LEGAL_ROUTES),
  },
  {
    // Every signed-in page lives inside the app shell (top bar, bottom tabs on phones).
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./layout/app-shell/app-shell').then((m) => m.AppShell),
    children: [
      {
        path: '',
        pathMatch: 'full',
        loadChildren: () => import('./features/home/home.routes').then((m) => m.HOME_ROUTES),
      },
      {
        // Buyer product search. Guarded by the held Buyer role (never the mode); sellers have no search.
        path: 'search',
        canActivate: [roleGuard('Buyer')],
        title: 'Search | JodVyapar',
        loadComponent: () => import('./features/search/search-page').then((m) => m.SearchPage),
      },
      {
        // Members only (the API returns 404 to anyone else); no role guard, a deal can be bought or sold.
        path: 'deals',
        title: 'Deals | JodVyapar',
        loadComponent: () => import('./features/deals/deals-page').then((m) => m.DealsPage),
      },
      {
        path: 'deals/:id',
        title: 'Deal | JodVyapar',
        loadComponent: () => import('./features/deals/deal-page').then((m) => m.DealPage),
      },
      {
        path: 'profile',
        loadChildren: () => import('./features/profile/profile.routes').then((m) => m.PROFILE_ROUTES),
      },
      // Listings. Guarded by the roles the user holds (never by the active mode).
      {
        path: 'my/products',
        canActivate: [roleGuard('Seller')],
        title: 'My products | JodVyapar',
        loadComponent: () => import('./features/catalog/my-products-page').then((m) => m.MyProductsPage),
      },
      {
        path: 'products/new',
        canActivate: [roleGuard('Seller')],
        canDeactivate: [unsavedChangesGuard],
        title: 'Add a product | JodVyapar',
        loadComponent: () => import('./features/catalog/product-form-page').then((m) => m.ProductFormPage),
      },
      {
        path: 'products/:id/edit',
        canActivate: [roleGuard('Seller')],
        canDeactivate: [unsavedChangesGuard],
        title: 'Edit product | JodVyapar',
        loadComponent: () => import('./features/catalog/product-form-page').then((m) => m.ProductFormPage),
      },
      {
        // Product page opened from search results (any signed-in user, so sellers can preview their own;
        // the seller is anonymous). The page sets its own title.
        path: 'products/:id',
        title: 'Product | JodVyapar',
        loadComponent: () => import('./features/search/product-detail-page').then((m) => m.ProductDetailPage),
      },
      {
        path: 'admin',
        canActivate: [roleGuard('Admin')],
        title: 'Admin | JodVyapar',
        ...comingSoon({
          icon: 'admin_panel_settings',
          heading: 'Admin tools are coming soon',
          message: 'User management and reports will live here.',
        }),
      },
      {
        path: 'forbidden',
        title: 'No access | JodVyapar',
        loadComponent: () => import('./features/errors/forbidden-page').then((m) => m.ForbiddenPage),
      },
      {
        path: '**',
        title: 'Page not found | JodVyapar',
        loadComponent: () => import('./features/errors/not-found-page').then((m) => m.NotFoundPage),
      },
    ],
  },
];
