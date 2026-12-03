import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import type { FunnelStep } from '../../../core/admin/admin.models';

/**
 * A horizontal funnel: one bar per step, its width relative to the first step, with the count and the
 * conversion from the previous step. Plain CSS (no chart library); readable without colour.
 */
@Component({
  selector: 'app-funnel-chart',
  template: `
    <ol class="steps" [attr.aria-label]="label()">
      @for (step of rows(); track step.key; let first = $first) {
        <li class="step">
          <div class="text">
            <span class="name">{{ step.label }}</span>
            <span class="count">{{ step.countText }}</span>
          </div>
          <div class="track" aria-hidden="true">
            <div class="bar" [style.width.%]="step.width"></div>
          </div>
          @if (!first) {
            <span class="rate">{{ step.rateText }} of the step before</span>
          }
        </li>
      }
    </ol>
  `,
  styles: `
    .steps {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .step {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-1);
    }
    .text {
      display: flex;
      justify-content: space-between;
      gap: var(--jv-space-2);
      font-size: var(--jv-font-size-sm);
    }
    .name {
      overflow-wrap: anywhere;
    }
    .count {
      font-weight: var(--jv-font-weight-semibold);
    }
    .track {
      height: var(--jv-space-3);
      overflow: hidden;
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-surface-muted);
    }
    .bar {
      height: 100%;
      min-width: var(--jv-space-1);
      border-radius: var(--jv-radius-pill);
      background: var(--jv-color-primary);
    }
    .rate {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FunnelChart {
  readonly steps = input.required<FunnelStep[]>();
  readonly label = input('Funnel');

  protected readonly rows = computed(() => {
    const steps = this.steps();
    const top = steps[0]?.count ?? 0;
    const number = new Intl.NumberFormat('en-IN');
    return steps.map((step) => ({
      ...step,
      width: top === 0 ? 0 : (step.count / top) * 100,
      countText: number.format(step.count),
      rateText: `${Math.round(step.conversionFromPrevious * 1000) / 10}%`,
    }));
  });
}
