import { Routes } from '@angular/router';

import { authGuard, marketplaceHomeGuard, roleGuard, unsavedChangesGuard, visitorMatch } from './core/auth/auth.guards';

const LANDING_DESCRIPTION =
  'Buy and sell across India with verified businesses. Search products, request quotes and agree a deal; contact ' +
  'details are shared only after both sides agree.';
const BROWSE_DESCRIPTION =
  'Browse products from businesses across India: textiles, agriculture, electronics, machinery, chemicals, ' +
  'packaging, food and construction materials. Request a quote in minutes.';
export const routes: Routes = [
  {
    // Signed-out visitors: the landing page, browse and product pages, in the public layout. For a signed-in user
    // visitorMatch fails and the same URLs reach the app shell below ("/" is then Home, or /admin for admin-only).
    path: '',
    canMatch: [visitorMatch],
    loadComponent: () => import('./layout/public-shell/public-shell').then((m) => m.PublicShell),
    children: [
      {
        path: '',
        pathMatch: 'full',
        title: 'JodVyapar | B2B marketplace for India',
        // Full width: the hero runs edge to edge; the page sets its own margins.
        data: { description: LANDING_DESCRIPTION, fullWidth: true },
        loadComponent: () => import('./features/public/landing-page').then((m) => m.LandingPage),
      },
      {
        path: 'browse',
        title: 'Browse products | JodVyapar',
        data: { browse: true, description: BROWSE_DESCRIPTION },
        loadComponent: () => import('./features/search/search-page').then((m) => m.SearchPage),
      },
      {
        // The page sets its own title and description.
        path: 'products/:id',
        title: 'Product | JodVyapar',
        loadComponent: () => import('./features/search/product-detail-page').then((m) => m.ProductDetailPage),
      },
    ],
  },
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
    // Printable A4 summary of a finalized deal: outside the shell so only the document prints.
    path: 'admin/deals/:id/summary',
    canActivate: [authGuard, roleGuard('Admin')],
    title: 'Deal summary | JodVyapar',
    loadComponent: () => import('./features/admin/deal-summary-page').then((m) => m.AdminDealSummaryPage),
  },
  {
    // Every signed-in page lives inside the app shell (top bar, bottom tabs on phones).
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./layout/app-shell/app-shell').then((m) => m.AppShell),
    children: [
      {
        // Admin-only accounts have no Home: the root URL (and the landing after login) opens /admin.
        path: '',
        pathMatch: 'full',
        canActivate: [marketplaceHomeGuard],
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
        // The public browse inside the shell (read-only cards, no scores): for sellers, who have no Search, and for
        // "See all" links. Buyers can use it too; their category tiles open Search instead.
        path: 'browse',
        canActivate: [roleGuard('Buyer', 'Seller')],
        title: 'Browse products | JodVyapar',
        data: { browse: true, description: BROWSE_DESCRIPTION },
        loadComponent: () => import('./features/search/search-page').then((m) => m.SearchPage),
      },
      {
        // A held Buyer or Seller role (a deal can be bought or sold); the API also checks membership (404 otherwise).
        path: 'deals',
        canActivate: [roleGuard('Buyer', 'Seller')],
        title: 'Deals | JodVyapar',
        loadComponent: () => import('./features/deals/deals-page').then((m) => m.DealsPage),
      },
      {
        path: 'deals/:id',
        canActivate: [roleGuard('Buyer', 'Seller')],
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
        // Admin area (held Admin role). Admin-only accounts land here; the API checks RequireAdmin as well.
        path: 'admin',
        canActivate: [roleGuard('Admin')],
        loadChildren: () => import('./features/admin/admin.routes').then((m) => m.ADMIN_ROUTES),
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
