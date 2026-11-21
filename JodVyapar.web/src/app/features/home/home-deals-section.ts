import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';

import { DealAttention } from '../../core/deals/deal-attention.service';
import { DealSummary } from '../../core/deals/deal.models';
import { DealsService } from '../../core/deals/deals.service';
import { errorMessage } from '../../core/forms/form-errors';
import { AlertBanner, Skeleton } from '../../shared/ui';
import { DealCard } from '../deals/deal-card';

const SHOWN = 3;

type Outcome = { deals: DealSummary[] } | { error: string };

/**
 * Home's "Deals needing your action": up to 3 deals where it is the user's move, in both modes. Reloads
 * whenever the attention count changes (the app shell polls it), so it stays current without its own timer.
 */
@Component({
  selector: 'app-home-deals-section',
  imports: [RouterLink, MatButtonModule, MatIcon, AlertBanner, Skeleton, DealCard],
  template: `
    <section class="section" aria-labelledby="home-deals-heading">
      <div class="head">
        <h2 id="home-deals-heading">
          Deals needing your action
          @if (attention.count() > 0) {
            <span class="count">{{ attention.count() }}</span>
          }
        </h2>
        <a mat-button routerLink="/deals">View all deals<mat-icon iconPositionEnd aria-hidden="true">arrow_forward</mat-icon></a>
      </div>

      @if (error(); as message) {
        <app-alert-banner type="error" title="Couldn't load your deals">
          <p>{{ message }}</p>
          <button mat-button type="button" class="jv-banner-action" (click)="attention.refresh(); reload()">Retry</button>
        </app-alert-banner>
      } @else if (deals(); as list) {
        @if (list.length) {
          <ul class="list">
            @for (deal of list; track deal.id) {
              <li><app-deal-card [deal]="deal" /></li>
            }
          </ul>
        } @else {
          <p class="empty"><mat-icon aria-hidden="true">task_alt</mat-icon>Nothing needs your action right now.</p>
        }
      } @else {
        <div aria-busy="true">
          <span class="jv-sr-only" role="status">Loading deals…</span>
          <app-skeleton shape="block" />
        </div>
      }
    </section>
  `,
  styles: `
    @use 'breakpoints' as bp;

    .section {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
    }
    .head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--jv-space-2);
    }
    h2 {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);
      font-size: var(--jv-font-size-lg);
    }
    .count {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: var(--jv-space-6);
      padding: 0 var(--jv-space-2);
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-primary);
      color: var(--jv-color-on-primary);
      font-size: var(--jv-font-size-sm);
    }
    .list {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: var(--jv-space-3);
      margin: 0;
      padding: 0;
      list-style: none;

      @include bp.up(md) {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }
    .empty {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);
      padding: var(--jv-space-4);
      border: var(--jv-border-width) dashed var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      color: var(--jv-color-text-muted);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class HomeDealsSection {
  protected readonly attention = inject(DealAttention);
  private readonly service = inject(DealsService);

  protected readonly deals = signal<DealSummary[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    toObservable(this.attention.count)
      .pipe(
        distinctUntilChanged(),
        switchMap(() => this.load()),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => this.show(outcome));
  }

  protected reload(): void {
    this.error.set(null);
    this.deals.set(null);
    this.load().subscribe((outcome) => this.show(outcome));
  }

  private load() {
    return this.service.list('needsMyAction', 1, SHOWN).pipe(
      map((page): Outcome => ({ deals: page.items })),
      catchError((err: unknown) => of<Outcome>({ error: errorMessage(err) })),
    );
  }

  private show(outcome: Outcome): void {
    if ('error' in outcome) {
      // Keep showing what we had when a background refresh fails.
      if (this.deals() === null) {
        this.error.set(outcome.error);
      }
      return;
    }
    this.error.set(null);
    this.deals.set(outcome.deals);
  }
}
