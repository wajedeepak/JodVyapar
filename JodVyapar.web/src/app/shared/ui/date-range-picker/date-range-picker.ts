import { ChangeDetectionStrategy, Component, computed, effect, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

import type { DateRange } from '../../../core/admin/admin.models';

/** Today in India (IST) as yyyy-MM-dd: the admin metrics count whole IST days. */
export function todayInIndia(now = new Date()): string {
  return new Date(now.getTime() + 330 * 60_000).toISOString().slice(0, 10);
}

/** The last `days` days including today, in India time. */
export function lastDays(days: number, now = new Date()): DateRange {
  const to = todayInIndia(now);
  const from = new Date(`${to}T00:00:00Z`);
  from.setUTCDate(from.getUTCDate() - (days - 1));
  return { from: from.toISOString().slice(0, 10), to };
}

export const MAX_RANGE_DAYS = 366;

/** Whole days in a range, inclusive. */
export function rangeDays(range: DateRange): number {
  return Math.round((Date.parse(`${range.to}T00:00:00Z`) - Date.parse(`${range.from}T00:00:00Z`)) / 86_400_000) + 1;
}

type Preset = '7' | '30' | 'custom';

/**
 * Last 7 days, Last 30 days or a custom range (two dates and Apply). Emits `rangeChange` with whole IST days.
 * Validates the custom range (start before end, at most 366 days) before emitting.
 */
@Component({
  selector: 'app-date-range-picker',
  imports: [FormsModule, MatButtonModule, MatButtonToggleModule, MatFormFieldModule, MatInputModule],
  template: `
    <mat-button-toggle-group [value]="preset()" (change)="choose($event.value)" aria-label="Date range" hideSingleSelectionIndicator>
      <mat-button-toggle value="7">Last 7 days</mat-button-toggle>
      <mat-button-toggle value="30">Last 30 days</mat-button-toggle>
      <mat-button-toggle value="custom">Custom</mat-button-toggle>
    </mat-button-toggle-group>

    @if (preset() === 'custom') {
      <form class="custom" (submit)="apply($event)" novalidate>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>From</mat-label>
          <input matInput type="date" name="from" [max]="today" [(ngModel)]="from" required />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>To</mat-label>
          <input matInput type="date" name="to" [max]="today" [(ngModel)]="to" required />
        </mat-form-field>
        <button mat-flat-button type="submit">Apply</button>
      </form>
      @if (error(); as message) {
        <p class="error" role="alert">{{ message }}</p>
      }
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
    }
    mat-button-toggle-group {
      align-self: flex-start;
      max-width: 100%;
      overflow-x: auto;
    }
    .custom {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--jv-space-3);
    }
    .error {
      color: var(--jv-color-error);
      font-size: var(--jv-font-size-sm);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DateRangePicker {
  readonly range = input.required<DateRange>();
  readonly rangeChange = output<DateRange>();

  protected readonly today = todayInIndia();
  protected from = '';
  protected to = '';
  protected readonly customOpen = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly preset = computed<Preset>(() => {
    if (this.customOpen()) {
      return 'custom';
    }
    const range = this.range();
    if (range.to === this.today) {
      if (range.from === lastDays(7).from) {
        return '7';
      }
      if (range.from === lastDays(30).from) {
        return '30';
      }
    }
    return 'custom';
  });

  constructor() {
    effect(() => {
      const range = this.range();
      this.from = range.from;
      this.to = range.to;
    });
  }

  protected choose(preset: Preset): void {
    this.error.set(null);
    if (preset === 'custom') {
      this.customOpen.set(true);
      return;
    }
    this.customOpen.set(false);
    this.rangeChange.emit(lastDays(Number(preset)));
  }

  protected apply(event: Event): void {
    event.preventDefault();
    if (!this.from || !this.to) {
      this.error.set('Please choose both dates.');
      return;
    }
    const range = { from: this.from, to: this.to };
    if (range.from > range.to) {
      this.error.set("The start date can't be after the end date.");
      return;
    }
    if (rangeDays(range) > MAX_RANGE_DAYS) {
      this.error.set(`Please choose at most ${MAX_RANGE_DAYS} days.`);
      return;
    }
    this.error.set(null);
    this.rangeChange.emit(range);
  }
}
