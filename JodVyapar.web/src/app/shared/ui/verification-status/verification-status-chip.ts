import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import type { DocumentVerificationStatus, VerificationDocumentStatus } from '../../../core/profile/profile.models';
import { Badge, BadgeVariant } from '../badge/badge';

type Status = DocumentVerificationStatus | VerificationDocumentStatus;

export const VERIFICATION_BADGES: Record<Status, { label: string; variant: BadgeVariant; icon: string }> = {
  None: { label: 'Not verified', variant: 'neutral', icon: 'gpp_maybe' },
  Pending: { label: 'Under review', variant: 'info', icon: 'hourglass_top' },
  Approved: { label: 'Verified', variant: 'success', icon: 'verified' },
  Rejected: { label: 'Not approved', variant: 'warning', icon: 'error_outline' },
};

/** Document verification status (of a user or one document): Not verified, Under review, Verified, Not approved. */
@Component({
  selector: 'app-verification-status-chip',
  imports: [Badge],
  template: `<app-badge [variant]="badge().variant" [icon]="badge().icon">{{ badge().label }}</app-badge>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class VerificationStatusChip {
  readonly status = input.required<Status>();

  protected readonly badge = computed(() => VERIFICATION_BADGES[this.status()]);
}
