import { Routes } from '@angular/router';

import { unsavedChangesGuard } from '../../core/auth/auth.guards';

/** Rendered inside the app shell, which already requires sign-in. */
export const PROFILE_ROUTES: Routes = [
  {
    path: '',
    title: 'My profile | JodVyapar',
    loadComponent: () => import('./my-profile-page').then((m) => m.MyProfilePage),
  },
  {
    path: 'edit',
    title: 'Edit profile | JodVyapar',
    canDeactivate: [unsavedChangesGuard],
    loadComponent: () => import('./edit-profile-page').then((m) => m.EditProfilePage),
  },
];
