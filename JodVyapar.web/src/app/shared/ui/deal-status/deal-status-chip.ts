import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { DEAL_STATUS_BADGES } from '../../../core/deals/deal-format';
import type { DealStatus } from '../../../core/deals/deal.models';
import { Badge, BadgeVariant } from '../badge/badge';

/**
 * A deal's status: Open (info), Finalized (success), Declined / Cancelled (neutral), Expired (warning).
 * On an open deal, `isMyTurn` shows "Your move" (primary) instead, so the user sees what needs them.
 */
@Component({
  selector: 'app-deal-status-chip',
  imports: [Badge],
  template: `<app-badge [variant]="badge().variant" [icon]="badge().icon">{{ badge().label }}</app-badge>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DealStatusChip {
  readonly status = input.required<DealStatus>();
  readonly isMyTurn = input(false);

  protected readonly badge = computed((): { label: string; variant: BadgeVariant; icon: string } =>
    this.status() === 'Open' && this.isMyTurn()
      ? { label: 'Your move', variant: 'primary', icon: 'pending_actions' }
      : DEAL_STATUS_BADGES[this.status()],
  );
}
