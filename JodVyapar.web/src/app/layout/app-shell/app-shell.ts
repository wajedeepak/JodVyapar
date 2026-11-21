import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

import { AuthService } from '../../core/auth/auth.service';
import { DealAttention } from '../../core/deals/deal-attention.service';
import { LogoMark, ModeSwitcher } from '../../shared/ui';
import { UserMenu } from './user-menu';

export interface NavItem {
  label: string;
  icon: string;
  link: string;
  /** Only highlight on an exact URL match (Home). */
  exact?: boolean;
  /** Shows the number of deals waiting for the user's move. */
  showsAttention?: boolean;
}

const HOME_NAV: NavItem = { label: 'Home', icon: 'home', link: '/', exact: true };
const SEARCH_NAV: NavItem = { label: 'Search', icon: 'search', link: '/search' };
const DEALS_NAV: NavItem = { label: 'Deals', icon: 'handshake', link: '/deals', showsAttention: true };
const PROFILE_NAV: NavItem = { label: 'Profile', icon: 'person_outline', link: '/profile' };
const ADMIN_NAV: NavItem = { label: 'Admin', icon: 'admin_panel_settings', link: '/admin' };

/**
 * Layout for every signed-in page (AuthLayout is for the sign-in pages). Phones (below 768px):
 * slim top bar + fixed bottom tab bar. From 768px: top bar with the navigation, the mode
 * switcher (Buyer + Seller users) and the user menu. Search shows only in Buying mode (sellers have
 * no search); Admins also get an Admin item.
 */
@Component({
  selector: 'app-shell',
  imports: [
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    MatIcon,
    LogoMark,
    ModeSwitcher,
    UserMenu,
  ],
  templateUrl: './app-shell.html',
  styleUrl: './app-shell.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppShell {
  protected readonly auth = inject(AuthService);
  protected readonly attention = inject(DealAttention);

  constructor() {
    // The Deals badge: polled every 30 seconds while the tab is visible, for as long as the shell lives.
    this.attention.start();
    inject(DestroyRef).onDestroy(() => this.attention.stop());
  }

  /**
   * Search only in Buying mode (the route is guarded by the held Buyer role). Admin only for users who
   * hold the Admin role (the route is guarded the same way).
   */
  protected readonly navItems = computed(() => [
    HOME_NAV,
    ...(this.auth.activeMode() === 'Buyer' ? [SEARCH_NAV] : []),
    DEALS_NAV,
    PROFILE_NAV,
    ...(this.auth.hasRole('Admin') ? [ADMIN_NAV] : []),
  ]);
}
