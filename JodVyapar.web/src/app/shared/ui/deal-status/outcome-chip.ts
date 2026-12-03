import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { OUTCOME_BADGES } from '../../../core/deals/deal-format';
import type { DealOutcomeStatus } from '../../../core/deals/deal.models';
import { Badge } from '../badge/badge';

/** The outcome of a finalized deal: Awaiting outcome (warning), Completed (success), Fell through (neutral). */
@Component({
  selector: 'app-outcome-chip',
  imports: [Badge],
  template: `<app-badge [variant]="badge().variant" [icon]="badge().icon">{{ badge().label }}</app-badge>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OutcomeChip {
  readonly outcome = input.required<DealOutcomeStatus>();

  protected readonly badge = computed(() => OUTCOME_BADGES[this.outcome()]);
}
