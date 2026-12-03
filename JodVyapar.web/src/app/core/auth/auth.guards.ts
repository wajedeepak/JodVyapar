import { inject } from '@angular/core';
import { CanActivateFn, CanDeactivateFn, CanMatchFn, Router } from '@angular/router';

import { UserRole } from './auth.models';
import { AuthService } from './auth.service';

/** Only signed-in users; others go to login and come back afterwards. */
export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.isLoggedIn()
    ? true
    : router.createUrlTree(['/auth/login'], { queryParams: { returnUrl: state.url } });
};

/**
 * Matches only for signed-out visitors: the public layout's routes ("/", /browse, /products/:id). For a signed-in user
 * it doesn't match, so the router goes on to the app shell's routes for the same URLs (Home or /admin, and so on).
 */
export const visitorMatch: CanMatchFn = () => !inject(AuthService).isLoggedIn();

/** Only signed-out users (login/register); signed-in users go home. */
export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.isLoggedIn() ? router.createUrlTree(['/']) : true;
};

/**
 * Only signed-in users holding one of the given roles (held roles, never the active mode). An admin-only
 * account is sent to /admin (its home); anyone else without the role sees the 403 page.
 */
export function roleGuard(...roles: UserRole[]): CanActivateFn {
  return (_route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isLoggedIn()) {
      return router.createUrlTree(['/auth/login'], { queryParams: { returnUrl: state.url } });
    }
    if (auth.hasRole(...roles)) {
      return true;
    }
    return router.createUrlTree([auth.isAdminOnly() ? '/admin' : '/forbidden']);
  };
}

/** Home for marketplace users; an admin-only account has no Home, so the root URL opens /admin. */
export const marketplaceHomeGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  return auth.isAdminOnly() ? inject(Router).createUrlTree(['/admin']) : true;
};

/** A page that can hold unsaved edits. */
export interface HasUnsavedChanges {
  /** Resolves true when it is fine to leave (nothing to lose, or the user agreed to discard). */
  confirmLeave(): boolean | Promise<boolean>;
}

/** Asks the page before navigating away, so unsaved edits are not lost by accident. */
export const unsavedChangesGuard: CanDeactivateFn<HasUnsavedChanges> = (component) => component.confirmLeave();
