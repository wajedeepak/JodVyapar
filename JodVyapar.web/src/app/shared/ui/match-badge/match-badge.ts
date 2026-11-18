import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';

import type { MatchLabel } from '../../../core/search/search.models';

/** Badge text for a score: "92% Best Match", "78% Good Match", or just "45% match" below the Good threshold. */
export function matchBadgeText(score: number, label: MatchLabel): string {
  switch (label) {
    case 'Best':
      return `${score}% Best Match`;
    case 'Good':
      return `${score}% Good Match`;
    default:
      return `${score}% match`;
  }
}

/**
 * How well a result matches: Best (success), Good (primary) or a subtle score with no label. The
 * label comes from the API (thresholds live in its configuration), never worked out here.
 */
@Component({
  selector: 'app-match-badge',
  imports: [MatIcon],
  template: `
    @if (label() !== 'None') {
      <mat-icon aria-hidden="true">{{ label() === 'Best' ? 'workspace_premium' : 'thumb_up_off_alt' }}</mat-icon>
    }
    {{ text() }}
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      align-items: center;
      gap: var(--jv-space-1);
      padding: var(--jv-space-1) var(--jv-space-2);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-surface);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-medium);
      line-height: var(--jv-line-height-tight);
      white-space: nowrap;
    }
    mat-icon {
      width: var(--jv-font-size-sm);
      height: var(--jv-font-size-sm);
      font-size: var(--jv-font-size-sm);
    }
    :host(.label-best) {
      border-color: var(--jv-color-success-border);
      background: var(--jv-color-success-soft);
      color: var(--jv-color-success);
      font-weight: var(--jv-font-weight-semibold);
    }
    :host(.label-good) {
      border-color: var(--jv-color-primary-border);
      background: var(--jv-color-primary-soft);
      color: var(--jv-color-primary);
      font-weight: var(--jv-font-weight-semibold);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[class]': '"label-" + label().toLowerCase()',
  },
})
export class MatchBadge {
  /** 0 to 100. */
  readonly score = input.required<number>();
  readonly label = input.required<MatchLabel>();

  protected readonly text = computed(() => matchBadgeText(this.score(), this.label()));
}
