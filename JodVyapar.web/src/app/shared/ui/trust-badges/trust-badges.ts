import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { Badge } from '../badge/badge';

/** The verification flags the API sends for a seller or deal party. Never the documents or the GSTIN itself. */
export interface TrustFlags {
  isEmailVerified: boolean;
  isGstinVerified: boolean;
  /** A GSTIN is on the profile (GST is optional). */
  hasGstin: boolean;
  /** An admin approved the user's business documents. */
  isDocumentsVerified: boolean;
}

export interface TrustBadge {
  key: 'email' | 'documents' | 'gst';
  label: string;
}

/**
 * The trust badges for a seller or deal party, in display order: "Email verified", "Documents verified", then
 * "GSTIN verified" (or "GST provided" when a GSTIN is given but not checked). Nothing for a missing GSTIN: GST
 * is optional. Never names the document or its type.
 */
export function trustBadges(flags: TrustFlags, options: { email?: boolean } = {}): TrustBadge[] {
  const badges: TrustBadge[] = [];
  if ((options.email ?? true) && flags.isEmailVerified) {
    badges.push({ key: 'email', label: 'Email verified' });
  }
  if (flags.isDocumentsVerified) {
    badges.push({ key: 'documents', label: 'Documents verified' });
  }
  if (flags.isGstinVerified) {
    badges.push({ key: 'gst', label: 'GSTIN verified' });
  } else if (flags.hasGstin) {
    badges.push({ key: 'gst', label: 'GST provided' });
  }
  return badges;
}

/** `trustBadges()` as success pills with a tick. Projected content (e.g. "Member since") follows them. */
@Component({
  selector: 'app-trust-badges',
  imports: [Badge],
  template: `
    @for (badge of badges(); track badge.key) {
      <app-badge variant="success" icon="verified">{{ badge.label }}</app-badge>
    }
    <ng-content />
  `,
  styles: `
    :host {
      display: flex;
      flex-wrap: wrap;
      gap: var(--jv-space-2);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TrustBadges {
  readonly flags = input.required<TrustFlags>();
  /** False leaves out "Email verified" (every visible seller has it, so result cards skip it). */
  readonly email = input(true);

  protected readonly badges = computed(() => trustBadges(this.flags(), { email: this.email() }));
}
