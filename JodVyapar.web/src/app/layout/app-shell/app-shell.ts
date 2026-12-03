import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject } from '@angular/core';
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
    // The Deals badge: polled every 30 seconds while the tab is visible, only for users who hold Buyer or Seller
    // (an admin-only account has no deals). Follows role changes, e.g. after adding a role.
    effect(() => (this.auth.hasMarketplaceRole() ? this.attention.start() : this.attention.stop()));
    inject(DestroyRef).onDestroy(() => this.attention.stop());
  }

  /**
   * Tabs come from HELD roles. Admin-only: Admin and Profile. Otherwise Home, Search (Buying mode only; the route
   * is guarded by the held Buyer role), Deals and Profile, plus Admin for users who also hold Admin.
   */
  protected readonly navItems = computed(() =>
    this.auth.isAdminOnly()
      ? [ADMIN_NAV, PROFILE_NAV]
      : [
          HOME_NAV,
          ...(this.auth.activeMode() === 'Buyer' ? [SEARCH_NAV] : []),
          DEALS_NAV,
          PROFILE_NAV,
          ...(this.auth.hasRole('Admin') ? [ADMIN_NAV] : []),
        ],
  );
}
