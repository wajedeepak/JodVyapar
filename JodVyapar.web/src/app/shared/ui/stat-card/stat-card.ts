import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';

/**
 * One number with a label, and optionally its change versus the previous period ("+12% vs previous 30 days").
 * `highlight` makes it the headline card. Pass `previous` only for period figures, not current totals.
 */
@Component({
  selector: 'app-stat-card',
  imports: [MatIcon],
  template: `
    <p class="label">{{ label() }}</p>
    <p class="value">{{ value() }}</p>
    @if (change(); as c) {
      <p class="change" [class.up]="c.direction === 'up'" [class.down]="c.direction === 'down'">
        @if (c.direction !== 'flat') {
          <mat-icon aria-hidden="true">{{ c.direction === 'up' ? 'trending_up' : 'trending_down' }}</mat-icon>
        }
        {{ c.text }}
      </p>
    }
    @if (hint(); as h) {
      <p class="hint">{{ h }}</p>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-1);
      padding: var(--jv-space-4);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
    :host(.highlight) {
      border-color: var(--jv-color-primary-border);
      background: var(--jv-color-primary-soft);
    }
    .label {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
      font-weight: var(--jv-font-weight-medium);
    }
    .value {
      font-size: var(--jv-font-size-2xl);
      font-weight: var(--jv-font-weight-bold);
      line-height: var(--jv-line-height-tight);
      overflow-wrap: anywhere;
    }
    :host(.highlight) .value {
      color: var(--jv-color-primary);
    }
    .change {
      display: inline-flex;
      align-items: center;
      gap: var(--jv-space-1);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-medium);

      mat-icon {
        width: var(--jv-font-size-sm);
        height: var(--jv-font-size-sm);
        font-size: var(--jv-font-size-sm);
      }
    }
    .up {
      color: var(--jv-color-success);
    }
    .down {
      color: var(--jv-color-error);
    }
    .hint {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.highlight]': 'highlight()' },
})
export class StatCard {
  readonly label = input.required<string>();
  /** Already formatted ("1,234", "₹12,000", "48%"). */
  readonly value = input.required<string>();
  readonly current = input<number | null>(null);
  readonly previous = input<number | null>(null);
  /** "vs previous 30 days". */
  readonly previousLabel = input('vs previous period');
  readonly hint = input<string | null>(null);
  readonly highlight = input(false);

  protected readonly change = computed(() => {
    const current = this.current();
    const previous = this.previous();
    if (current === null || previous === null) {
      return null;
    }
    if (previous === 0) {
      return current === 0
        ? { direction: 'flat' as const, text: `No change ${this.previousLabel()}` }
        : { direction: 'up' as const, text: `New ${this.previousLabel()} (was 0)` };
    }
    const percent = Math.round(((current - previous) / previous) * 100);
    const direction = percent > 0 ? 'up' : percent < 0 ? 'down' : 'flat';
    return { direction, text: `${percent > 0 ? '+' : ''}${percent}% ${this.previousLabel()}` } as const;
  });
}
