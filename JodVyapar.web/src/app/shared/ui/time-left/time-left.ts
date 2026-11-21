import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatIcon } from '@angular/material/icon';
import { interval } from 'rxjs';

import { isExpiringSoon, timeLeft } from '../../../core/deals/deal-format';

/**
 * How long an open offer has left: "Expires in 2d 4h" with a timer icon, in warning colours under 12 hours,
 * "Expired" once the time has passed. Updates itself every 30 seconds. `prefix` replaces "Expires in".
 */
@Component({
  selector: 'app-time-left',
  imports: [MatIcon],
  template: `
    <mat-icon aria-hidden="true">schedule</mat-icon>
    @if (left(); as text) {
      {{ prefix() }} {{ text }}
    } @else {
      Expired
    }
  `,
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
      gap: var(--jv-space-1);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-medium);
      white-space: nowrap;
    }
    :host(.is-soon) {
      color: var(--jv-color-warning);
    }
    mat-icon {
      width: var(--jv-font-size-sm);
      height: var(--jv-font-size-sm);
      font-size: var(--jv-font-size-sm);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.is-soon]': 'soon()' },
})
export class TimeLeft {
  readonly expiresAt = input.required<string>();
  readonly prefix = input('Expires in');

  private readonly now = signal(Date.now());

  protected readonly left = computed(() => timeLeft(this.expiresAt(), this.now()));
  protected readonly soon = computed(() => isExpiringSoon(this.expiresAt(), this.now()));

  constructor() {
    interval(30_000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.now.set(Date.now()));
  }
}
