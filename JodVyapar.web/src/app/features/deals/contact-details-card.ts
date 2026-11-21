import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';

import { ContactDetails, DealRole } from '../../core/deals/deal.models';
import { Avatar } from '../../shared/ui';

/**
 * The other party's details on a finalized deal: name, company, location, GSTIN, and mobile and email as
 * tap-to-call and tap-to-email links. Never shown before a deal is finalized (the API doesn't send them).
 */
@Component({
  selector: 'app-contact-details-card',
  imports: [MatButtonModule, MatIcon, Avatar],
  template: `
    <h2 class="heading">{{ role() === 'Buyer' ? "Buyer's" : "Seller's" }} contact details</h2>
    <div class="who">
      <app-avatar [name]="contact().fullName" />
      <div class="identity">
        <p class="name">{{ contact().fullName }}</p>
        <p class="company">{{ contact().companyName }}</p>
      </div>
    </div>
    <dl class="details">
      <dt>Mobile</dt>
      <dd><a [href]="tel()">+91 {{ contact().mobile }}</a></dd>
      <dt>Email</dt>
      <dd><a [href]="mailto()">{{ contact().email }}</a></dd>
      <dt>GSTIN</dt>
      <dd>{{ contact().gstin ?? 'Not provided' }}</dd>
      <dt>Location</dt>
      <dd>{{ contact().cityName }}, {{ contact().stateName }}</dd>
    </dl>
    <div class="actions">
      <a mat-flat-button [href]="tel()"><mat-icon aria-hidden="true">call</mat-icon>Call</a>
      <a mat-stroked-button [href]="mailto()"><mat-icon aria-hidden="true">mail</mat-icon>Email</a>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
      padding: var(--jv-space-5);
      border: var(--jv-border-width) solid var(--jv-color-success-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
    .heading {
      font-size: var(--jv-font-size-md);
    }
    .who {
      display: flex;
      align-items: center;
      gap: var(--jv-space-3);
    }
    .identity {
      min-width: 0;
    }
    .name {
      font-weight: var(--jv-font-weight-semibold);
    }
    .company {
      color: var(--jv-color-text-muted);
      overflow-wrap: anywhere;
    }
    .details {
      display: grid;
      grid-template-columns: max-content minmax(0, 1fr);
      gap: var(--jv-space-2) var(--jv-space-4);
      margin: 0;
      font-size: var(--jv-font-size-sm);
    }
    dt {
      color: var(--jv-color-text-muted);
    }
    dd {
      margin: 0;
      overflow-wrap: anywhere;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--jv-space-2);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ContactDetailsCard {
  readonly contact = input.required<ContactDetails>();
  /** The other party's role in the deal. */
  readonly role = input.required<DealRole>();

  protected readonly tel = computed(() => `tel:+91${this.contact().mobile}`);
  protected readonly mailto = computed(() => `mailto:${this.contact().email}`);
}
