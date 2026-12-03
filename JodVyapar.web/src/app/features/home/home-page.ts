import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Router, RouterLink } from '@angular/router';
import { catchError, of, switchMap } from 'rxjs';

import { ActiveMode } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { ProductService } from '../../core/listings/product.service';
import { RoleActions } from '../../core/profile/role-actions.service';
import { SEARCH_QUERY_MAX_LENGTH } from '../../core/search/search.models';
import { Badge, PageHeader, PrimaryButton } from '../../shared/ui';
import { DiscoverySections } from '../public/discovery-sections';
import { HomeDealsSection } from './home-deals-section';

export interface ActionCard {
  title: string;
  description: string;
  icon: string;
  link: string;
  /** Shows how many of the seller's products are live. */
  showsActiveCount?: boolean;
}

/**
 * What Home offers in each mode, besides "Deals needing your action" (both modes). Buyers get the
 * search bar instead of cards.
 */
export const MODE_ACTIONS: Record<ActiveMode, readonly ActionCard[]> = {
  Buyer: [],
  Seller: [
    { title: 'Add a product', description: 'List what you sell so buyers can find it.', icon: 'add_box', link: '/products/new' },
    {
      title: 'My products',
      description: 'Edit, pause or remove what you have listed.',
      icon: 'inventory_2',
      link: '/my/products',
      showsActiveCount: true,
    },
  ],
};

const ROLE_PROMPTS = {
  Buyer: { title: 'Buying too?', text: 'Add the Buyer role to find products and request quotes.' },
  Seller: { title: 'Selling too?', text: 'Add the Seller role to list your products.' },
} as const;

function greetingFor(hour: number): string {
  if (hour < 12) {
    return 'Good morning';
  }
  return hour < 17 ? 'Good afternoon' : 'Good evening';
}

@Component({
  selector: 'app-home-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatIcon,
    MatInputModule,
    Badge,
    PageHeader,
    PrimaryButton,
    HomeDealsSection,
    DiscoverySections,
  ],
  templateUrl: './home-page.html',
  styleUrl: './home-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class HomePage {
  protected readonly auth = inject(AuthService);
  protected readonly roleActions = inject(RoleActions);
  private readonly products = inject(ProductService);
  private readonly router = inject(Router);

  protected readonly maxLength = SEARCH_QUERY_MAX_LENGTH;
  protected readonly searchText = new FormControl('', { nonNullable: true });

  /** Live products in Selling mode; null while loading, if it failed, or in Buying mode (no count shown). */
  protected readonly activeCount = toSignal(
    toObservable(this.auth.activeMode).pipe(
      switchMap((mode) => (mode === 'Seller' ? this.products.countActive().pipe(catchError(() => of(null))) : of(null))),
    ),
    { initialValue: null },
  );

  protected readonly greeting = computed(() => {
    const firstName = this.auth.currentUser()?.fullName.trim().split(/\s+/)[0];
    return `${greetingFor(new Date().getHours())}${firstName ? `, ${firstName}` : ''}`;
  });

  protected readonly subtitle = computed(() => {
    switch (this.auth.activeMode()) {
      case 'Buyer':
        return this.auth.canSwitchMode()
          ? "You're in Buying mode. Switch to Selling any time from the top bar or your menu."
          : 'Find the products you need and request quotes from sellers.';
      case 'Seller':
        return this.auth.canSwitchMode()
          ? "You're in Selling mode. Switch to Buying any time from the top bar or your menu."
          : 'List your products so buyers can find them.';
      default:
        // Admin-only accounts never reach Home (marketplaceHomeGuard sends them to /admin).
        return '';
    }
  });

  protected readonly cards = computed(() => {
    const mode = this.auth.activeMode();
    return mode ? MODE_ACTIONS[mode] : [];
  });

  protected readonly prompt = computed(() => {
    const role = this.roleActions.missingRole();
    return role ? { role, ...ROLE_PROMPTS[role] } : null;
  });

  /** Opens Search with the typed text (or the empty "Search for what you need" page). */
  protected search(event: Event): void {
    event.preventDefault();
    const q = this.searchText.value.trim();
    this.router.navigate(['/search'], { queryParams: q ? { q } : {} });
  }

  protected addMissingRole(): void {
    const role = this.roleActions.missingRole();
    if (role) {
      this.roleActions.addRole(role).subscribe();
    }
  }
}
