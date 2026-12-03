import { Routes } from '@angular/router';

/**
 * The admin area, inside the app shell. The parent route is guarded by roleGuard('Admin') (held role);
 * the printable deal summary lives outside the shell (see app.routes.ts).
 */
export const ADMIN_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () => import('./admin-layout').then((m) => m.AdminLayout),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'overview' },
      { path: 'overview', title: 'Overview | Admin', loadComponent: () => import('./overview-page').then((m) => m.OverviewPage) },
      { path: 'users', title: 'Users | Admin', loadComponent: () => import('./users-page').then((m) => m.AdminUsersPage) },
      { path: 'users/:id', title: 'User | Admin', loadComponent: () => import('./user-detail-page').then((m) => m.AdminUserPage) },
      { path: 'products', title: 'Products | Admin', loadComponent: () => import('./products-page').then((m) => m.AdminProductsPage) },
      { path: 'products/:id', title: 'Product | Admin', loadComponent: () => import('./product-detail-page').then((m) => m.AdminProductPage) },
      { path: 'deals', title: 'Deals | Admin', loadComponent: () => import('./deals-page').then((m) => m.AdminDealsPage) },
      { path: 'deals/:id', title: 'Deal | Admin', loadComponent: () => import('./deal-detail-page').then((m) => m.AdminDealPage) },
      { path: 'verifications', title: 'Verifications | Admin', loadComponent: () => import('./verifications-page').then((m) => m.AdminVerificationsPage) },
      { path: 'verifications/:id', title: 'Verification | Admin', loadComponent: () => import('./verification-detail-page').then((m) => m.AdminVerificationPage) },
      { path: 'reports', title: 'Reports | Admin', loadComponent: () => import('./reports-page').then((m) => m.AdminReportsPage) },
      { path: 'reports/:id', title: 'Report | Admin', loadComponent: () => import('./report-detail-page').then((m) => m.AdminReportPage) },
      { path: 'categories', title: 'Categories | Admin', loadComponent: () => import('./categories-page').then((m) => m.AdminCategoriesPage) },
      { path: 'audit-log', title: 'Audit log | Admin', loadComponent: () => import('./audit-log-page').then((m) => m.AdminAuditLogPage) },
    ],
  },
];
