import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatBottomSheet } from '@angular/material/bottom-sheet';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, map, of, startWith } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { formatMoney, totalOf } from '../../core/deals/deal-format';
import { DEAL_ERROR_CODES, NOTE_MAX_LENGTH, QUALITY_MAX_LENGTH, QuoteProduct, QuoteRequestResult } from '../../core/deals/deal.models';
import { DealsService, problemCode } from '../../core/deals/deals.service';
import { focusFirstInvalid } from '../../core/forms/focus-invalid';
import { applyServerErrors, controlError } from '../../core/forms/form-errors';
import { injectOverlay, openResponsive } from '../../core/layout/responsive-overlay';
import { formatMoneyRange, formatQuantity } from '../../core/listings/listing-format';
import { amountValidator, notPastDate, todayIso, toAmount } from '../../core/listings/listing-validators';
import { ProfileService } from '../../core/profile/profile.service';
import { AlertBanner, PrimaryButton, Skeleton, StateCityFields, TextField } from '../../shared/ui';

/** What the deal page shows once it opens after a quote request (passed as router state). */
export interface DealNotice {
  notice: string;
}

const MESSAGES: Record<string, Record<string, string>> = {
  quantity: { required: 'Please enter a quantity.', amount: 'Please enter a quantity above 0, with up to 2 decimals.' },
  targetPrice: { amount: 'Please enter a price above 0, with up to 2 decimals.' },
  quality: { required: 'Please describe the quality or specification.', maxlength: `Please use ${QUALITY_MAX_LENGTH} characters or fewer.` },
  note: { maxlength: `Please use ${NOTE_MAX_LENGTH} characters or fewer.` },
  neededBy: { pastDate: "The needed-by date can't be in the past." },
};

/**
 * The quote request form (a dialog from md, a bottom sheet on phones): quantity in the product's unit,
 * optional target price, quality, note, delivery state and city (prefilled from the profile) and an
 * optional needed-by date. Shows the live total, a below-minimum-order notice and the no-contact hint.
 * Closes with the API result.
 */
@Component({
  selector: 'app-request-quote-sheet',
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, AlertBanner, PrimaryButton, Skeleton, StateCityFields, TextField],
  template: `
    <div class="header">
      <div class="heading">
        <h2 id="request-quote-title">Request a quote</h2>
        <p class="product">{{ product.title }}</p>
        <p class="listed">Listed at {{ listedPrice }} · minimum order {{ moq }}</p>
      </div>
      <button mat-icon-button type="button" aria-label="Close" (click)="overlay.close()">
        <mat-icon aria-hidden="true">close</mat-icon>
      </button>
    </div>

    @if (formError(); as message) {
      <app-alert-banner type="error">{{ message }}</app-alert-banner>
    }

    <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="form">
      <div class="row">
        <app-text-field
          [control]="form.controls.quantity"
          [label]="'Quantity (' + product.unitSymbol + ')'"
          inputmode="decimal"
          [errorMessages]="messages['quantity']"
          [autofocus]="true"
        />
        <app-text-field
          [control]="form.controls.targetPrice"
          [label]="'Target price per ' + product.unitSymbol + ' (optional)'"
          inputmode="decimal"
          prefix="₹"
          hint="Leave blank to ask the seller for their price."
          [errorMessages]="messages['targetPrice']"
        />
      </div>

      @if (belowMoq()) {
        <app-alert-banner type="warning">
          Below the minimum order of {{ moq }}. You can still ask; the seller decides.
        </app-alert-banner>
      }

      <p class="total" aria-live="polite">
        @if (total(); as t) {
          Estimated total <strong>{{ t }}</strong>
        } @else {
          The total appears once there's a price.
        }
      </p>

      <app-text-field
        [control]="form.controls.quality"
        label="Quality or specification"
        [maxlength]="qualityMax"
        placeholder="e.g. 40s combed, on cones"
        [errorMessages]="messages['quality']"
      />
      <app-text-field
        [control]="form.controls.note"
        label="Note (optional)"
        [maxlength]="noteMax"
        [errorMessages]="messages['note']"
      />

      <fieldset class="delivery">
        <legend>Deliver to</legend>
        @if (prefilled()) {
          <app-state-city-fields [stateControl]="form.controls.deliveryStateId" [cityControl]="form.controls.deliveryCityId" />
        } @else {
          <app-skeleton shape="block" />
        }
      </fieldset>

      <mat-form-field>
        <mat-label>Needed by (optional)</mat-label>
        <input matInput type="date" [min]="today" [formControl]="form.controls.neededBy" />
        <mat-error>{{ error('neededBy') }}</mat-error>
      </mat-form-field>

      <p class="hint">
        <mat-icon aria-hidden="true">lock</mat-icon>
        Please don't include contact details. They are shared after the deal is finalized.
      </p>

      <div class="actions">
        <button mat-button type="button" (click)="overlay.close()">Cancel</button>
        <app-primary-button type="submit" label="Send request" loadingLabel="Sending…" [loading]="sending()" />
      </div>
    </form>
  `,
  styles: `
    @use 'breakpoints' as bp;

    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
      width: min(var(--jv-card-width-wide), 100%);
      padding: var(--jv-space-4) var(--jv-space-4) var(--jv-space-5);

      @include bp.up(md) {
        padding: var(--jv-space-6);
      }
    }
    .header {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      gap: var(--jv-space-3);
    }
    .heading {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-1);
      min-width: 0;
    }
    h2 {
      font-size: var(--jv-font-size-lg);
    }
    .product {
      font-weight: var(--jv-font-weight-semibold);
      overflow-wrap: anywhere;
    }
    .listed,
    .total,
    .hint {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
    .form {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-2);
    }
    .row {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: 0 var(--jv-space-3);

      @include bp.up(sm) {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }
    .total strong {
      color: var(--jv-color-text);
    }
    .delivery {
      margin: 0;
      padding: 0;
      border: 0;

      legend {
        margin-bottom: var(--jv-space-2);
        font-size: var(--jv-font-size-sm);
        font-weight: var(--jv-font-weight-semibold);
      }
    }
    mat-form-field {
      width: 100%;
    }
    .hint {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);

      mat-icon {
        flex: none;
        width: var(--jv-icon-size-sm);
        height: var(--jv-icon-size-sm);
        font-size: var(--jv-icon-size-sm);
      }
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      justify-content: flex-end;
      gap: var(--jv-space-2);
      margin-top: var(--jv-space-2);
    }
  `,
  // Default: field errors depend on FormControl state, which is not a signal.
  changeDetection: ChangeDetectionStrategy.Default,
  host: { role: 'dialog', 'aria-labelledby': 'request-quote-title' },
})
export class RequestQuoteSheet {
  protected readonly overlay = injectOverlay<QuoteProduct, QuoteRequestResult>();
  private readonly deals = inject(DealsService);
  private readonly profiles = inject(ProfileService);
  private readonly host = inject(ElementRef<HTMLElement>);

  protected readonly product = this.overlay.data;
  protected readonly messages = MESSAGES;
  protected readonly qualityMax = QUALITY_MAX_LENGTH;
  protected readonly noteMax = NOTE_MAX_LENGTH;
  protected readonly today = todayIso();
  protected readonly listedPrice = `${formatMoneyRange(this.product.priceMin, this.product.priceMax)} / ${this.product.unitSymbol}`;
  protected readonly moq = formatQuantity(this.product.minOrderQty, this.product.unitSymbol);

  protected readonly form = new FormGroup({
    quantity: new FormControl('', { nonNullable: true, validators: [Validators.required, amountValidator] }),
    targetPrice: new FormControl('', { nonNullable: true, validators: [amountValidator] }),
    quality: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(QUALITY_MAX_LENGTH)] }),
    note: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(NOTE_MAX_LENGTH)] }),
    deliveryStateId: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    deliveryCityId: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    neededBy: new FormControl('', { nonNullable: true, validators: [notPastDate] }),
  });

  /** The location fields render once the profile's state and city are in the controls (or the load failed). */
  protected readonly prefilled = signal(false);
  protected readonly sending = signal(false);
  protected readonly formError = signal<string | null>(null);

  private readonly values = toSignal(this.form.valueChanges.pipe(startWith(this.form.getRawValue()), map(() => this.form.getRawValue())), {
    requireSync: true,
  });

  protected readonly belowMoq = computed(() => {
    const quantity = this.amount(this.values().quantity);
    return quantity !== null && quantity < this.product.minOrderQty;
  });

  protected readonly total = computed(() => {
    const value = totalOf(this.amount(this.values().quantity), this.amount(this.values().targetPrice));
    return value === null ? null : formatMoney(value);
  });

  constructor() {
    this.profiles
      .getMine()
      .pipe(catchError(() => of(null)))
      .subscribe((profile) => {
        if (profile?.company) {
          this.form.patchValue({ deliveryStateId: profile.company.stateId, deliveryCityId: profile.company.cityId });
        }
        this.prefilled.set(true);
      });
  }

  protected error(field: keyof typeof this.form.controls): string | null {
    return controlError(this.form.controls[field], MESSAGES[field]);
  }

  protected submit(): void {
    this.formError.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      focusFirstInvalid(this.host.nativeElement);
      return;
    }

    const value = this.form.getRawValue();
    this.sending.set(true);
    this.deals
      .requestQuote({
        productId: this.product.id,
        quantity: toAmount(value.quantity)!,
        targetPrice: toAmount(value.targetPrice),
        quality: value.quality.trim(),
        note: value.note.trim() || null,
        deliveryStateId: value.deliveryStateId,
        deliveryCityId: value.deliveryCityId,
        neededBy: value.neededBy || null,
      })
      .subscribe({
        next: (result) => this.overlay.close(result),
        error: (err: unknown) => {
          this.sending.set(false);
          this.formError.set(this.describeError(err));
          focusFirstInvalid(this.host.nativeElement);
        },
      });
  }

  private describeError(err: unknown): string | null {
    if (err instanceof HttpErrorResponse && err.status === 404) {
      return 'This product is no longer available.';
    }
    if (problemCode(err) === DEAL_ERROR_CODES.quoteLimit) {
      return (err as HttpErrorResponse).error?.detail ?? 'You have sent the most quote requests allowed today. Please try again tomorrow.';
    }
    return applyServerErrors(this.form, err);
  }

  private amount(text: string): number | null {
    return text.trim() && !amountValidator(new FormControl(text, { nonNullable: true })) ? Number(text) : null;
  }
}

/** The URL to come back to after signing in: the product page, opening the quote form. */
export function quoteReturnUrl(productId: string): string {
  return `/products/${encodeURIComponent(productId)}?quote=1`;
}

/**
 * "Request quote" on search cards and the product page (Buyer role; never on your own product, which
 * the caller decides). Opens {@link RequestQuoteSheet}, then the deal, with a short message when an
 * open deal already existed.
 *
 * A signed-out visitor gets "Sign in to request a quote" (and "Create an account"); both come back to the product
 * with `?quote=1`, and the product page passes `autoOpen`, so the form opens once they're in. A signed-in seller
 * without the Buyer role gets a hint to add it.
 */
@Component({
  selector: 'app-request-quote-button',
  imports: [RouterLink, MatButtonModule, MatIcon],
  template: `
    @if (canRequest()) {
      <button mat-flat-button type="button" (click)="open()">
        <mat-icon aria-hidden="true">request_quote</mat-icon>
        Request quote
      </button>
    } @else if (isVisitor()) {
      <a mat-flat-button routerLink="/auth/login" [queryParams]="{ returnUrl: returnUrl() }">
        <mat-icon aria-hidden="true">login</mat-icon>
        Sign in to request a quote
      </a>
      <a mat-button routerLink="/auth/register" [queryParams]="{ role: 'Buyer', returnUrl: returnUrl() }">New here? Create a free account</a>
    } @else if (needsBuyerRole()) {
      <p class="hint">To request quotes, add the Buyer role on <a routerLink="/profile">your profile</a>.</p>
    }
  `,
  styles: `
    :host {
      position: relative;
      z-index: 1;
      display: flex;
      flex-direction: column;
      align-items: stretch;
      gap: var(--jv-space-2);
    }
    :host:empty {
      display: none;
    }
    .hint {
      margin: 0;
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequestQuoteButton {
  private readonly dialog = inject(MatDialog);
  private readonly sheet = inject(MatBottomSheet);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly auth = inject(AuthService);

  readonly product = input.required<QuoteProduct>();
  /** Open the form straight away (once), e.g. after signing in from this product. Ignored without the Buyer role. */
  readonly autoOpen = input(false);

  /** Quote requests need the held Buyer role (the API checks it too). */
  protected readonly canRequest = computed(() => this.auth.isLoggedIn() && this.auth.hasRole('Buyer'));
  protected readonly isVisitor = computed(() => !this.auth.isLoggedIn());
  protected readonly needsBuyerRole = computed(() => this.auth.isLoggedIn() && this.auth.hasRole('Seller') && !this.auth.hasRole('Buyer'));
  protected readonly returnUrl = computed(() => quoteReturnUrl(this.product().id));

  private autoOpened = false;

  constructor() {
    effect(() => {
      if (this.autoOpen() && this.canRequest() && !this.autoOpened) {
        this.autoOpened = true;
        untracked(() => {
          // Drop ?quote=1 so a refresh or Back doesn't open the form again.
          this.router.navigate([], { relativeTo: this.route, queryParams: { quote: null }, queryParamsHandling: 'merge', replaceUrl: true });
          this.open();
        });
      }
    });
  }

  protected open(): void {
    openResponsive<QuoteProduct, QuoteRequestResult>(this.dialog, this.sheet, RequestQuoteSheet, this.product()).subscribe((result) => {
      if (!result) {
        return;
      }
      const state: DealNotice = {
        notice: result.existing
          ? 'You already have an open deal for this product, so we opened it.'
          : 'Quote request sent. We have let the seller know.',
      };
      this.router.navigate(['/deals', result.deal.id], { state });
    });
  }
}
