import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';

import type { MatchReason } from '../../../core/search/search.models';

/** The short reasons behind a match score as small chips: a tick for positive ones, plain for the rest. */
@Component({
  selector: 'app-match-reasons',
  imports: [MatIcon],
  template: `
    @if (reasons().length) {
      <ul class="reasons" aria-label="Why it matches">
        @for (reason of reasons(); track reason.text) {
          <li [class.positive]="reason.isPositive">
            @if (reason.isPositive) {
              <mat-icon aria-hidden="true">check</mat-icon>
            }
            {{ reason.text }}
          </li>
        }
      </ul>
    }
  `,
  styles: `
    .reasons {
      display: flex;
      flex-wrap: wrap;
      gap: var(--jv-space-1);
      margin: 0;
      padding: 0;
      list-style: none;
    }
    li {
      display: inline-flex;
      align-items: center;
      gap: var(--jv-space-1);
      padding: var(--jv-space-1) var(--jv-space-2);
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-surface-muted);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      line-height: var(--jv-line-height-tight);
    }
    li.positive {
      background: var(--jv-color-success-soft);
      color: var(--jv-color-success);
    }
    mat-icon {
      width: var(--jv-font-size-sm);
      height: var(--jv-font-size-sm);
      font-size: var(--jv-font-size-sm);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MatchReasons {
  readonly reasons = input.required<readonly MatchReason[]>();
}
