import { Injectable, Injector, inject, runInInjectionContext, signal } from '@angular/core';
import { Subscription, catchError, of } from 'rxjs';

import { AuthService } from '../auth/auth.service';
import { pollWhileVisible } from '../polling/poll-while-visible';
import { DealsService } from './deals.service';

/**
 * How many deals are waiting for the signed-in user's move: the Deals tab badge and Home. The app shell
 * starts polling (every 30 seconds while the tab is visible); pages call `refresh()` after an action.
 * A failed request keeps the last known count.
 */
@Injectable({ providedIn: 'root' })
export class DealAttention {
  private readonly deals = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly injector = inject(Injector);
  private polling: Subscription | null = null;

  readonly count = signal(0);

  /** Starts polling once (safe to call again). The app shell starts it for Buyer/Seller holders only. */
  start(): void {
    if (this.polling) {
      return;
    }
    this.refresh();
    this.polling = runInInjectionContext(this.injector, () => pollWhileVisible()).subscribe(() => this.refresh());
  }

  stop(): void {
    this.polling?.unsubscribe();
    this.polling = null;
  }

  refresh(): void {
    if (!this.auth.isLoggedIn()) {
      return;
    }
    this.deals
      .attentionCount()
      .pipe(catchError(() => of(null)))
      .subscribe((count) => {
        if (count !== null) {
          this.count.set(count);
        }
      });
  }
}
