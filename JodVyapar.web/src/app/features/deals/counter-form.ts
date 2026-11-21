import { ChangeDetectionStrategy, Component, ElementRef, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { map, startWith } from 'rxjs';

import { formatMoney, totalOf } from '../../core/deals/deal-format';
import { CounterRequest, DealTerms, NOTE_MAX_LENGTH, QUALITY_MAX_LENGTH } from '../../core/deals/deal.models';
import { focusFirstInvalid } from '../../core/forms/focus-invalid';
import { applyServerErrors } from '../../core/forms/form-errors';
import { formatQuantity } from '../../core/listings/listing-format';
import { amountValidator, toAmount } from '../../core/listings/listing-validators';
import { AlertBanner, PrimaryButton, TextField } from '../../shared/ui';

const MESSAGES: Record<string, Record<string, string>> = {
  quantity: { required: 'Please enter a quantity.', amount: 'Please enter a quantity above 0, with up to 2 decimals.' },
  price: { required: 'Please enter a price per unit.', amount: 'Please enter a price above 0, with up to 2 decimals.' },
  quality: { required: 'Please describe the quality or specification.', maxlength: `Please use ${QUALITY_MAX_LENGTH} characters or fewer.` },
  note: { maxlength: `Please use ${NOTE_MAX_LENGTH} characters or fewer.` },
};

/**
 * A counter-offer: quantity, price per unit, quality and note only (nothing else is negotiable),
 * prefilled with the current terms. Shows the live total, a below-minimum-order notice and how many
 * counters are left. The page sends it (`send`) and hands any API error back through `showError`.
 */
@Component({
  selector: 'app-counter-form',
  imports: [ReactiveFormsModule, MatButtonModule, MatIcon, AlertBanner, PrimaryButton, TextField],
  template: `
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="form" aria-labelledby="counter-title">
      <h3 id="counter-title">Your counter-offer</h3>
      @if (formError(); as message) {
        <app-alert-banner type="error">{{ message }}</app-alert-banner>
      }
      <div class="row">
        <app-text-field
          [control]="form.controls.quantity"
          [label]="'Quantity (' + unitSymbol() + ')'"
          inputmode="decimal"
          [errorMessages]="messages['quantity']"
          [autofocus]="true"
        />
        <app-text-field
          [control]="form.controls.price"
          [label]="'Price per ' + unitSymbol()"
          inputmode="decimal"
          prefix="₹"
          [errorMessages]="messages['price']"
        />
      </div>
      @if (belowMoq()) {
        <app-alert-banner type="warning">Below the minimum order of {{ moq() }}.</app-alert-banner>
      }
      <app-text-field [control]="form.controls.quality" label="Quality or specification" [maxlength]="qualityMax" [errorMessages]="messages['quality']" />
      <app-text-field [control]="form.controls.note" label="Note (optional)" [maxlength]="noteMax" [errorMessages]="messages['note']" />

      <p class="summary" aria-live="polite">
        @if (total(); as t) {
          Total <strong>{{ t }}</strong> ·
        }
        {{ countersLeft() === 1 ? '1 counter-offer left' : countersLeft() + ' counter-offers left' }} on this deal
      </p>
      <p class="hint"><mat-icon aria-hidden="true">lock</mat-icon>Please don't include contact details.</p>

      <div class="actions">
        <button mat-button type="button" (click)="cancelled.emit()">Cancel</button>
        <app-primary-button type="submit" label="Send counter-offer" loadingLabel="Sending…" [loading]="sending()" />
      </div>
    </form>
  `,
  styles: `
    @use 'breakpoints' as bp;

    .form {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-2);
    }
    h3 {
      font-size: var(--jv-font-size-md);
    }
    .row {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: 0 var(--jv-space-3);

      @include bp.up(sm) {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }
    .summary,
    .hint {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
    .summary strong {
      color: var(--jv-color-text);
    }
    .hint {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);

      mat-icon {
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
    }
  `,
  // Default: field errors depend on FormControl state, which is not a signal.
  changeDetection: ChangeDetectionStrategy.Default,
})
export class CounterForm implements OnInit {
  private readonly host = inject(ElementRef<HTMLElement>);

  readonly terms = input.required<DealTerms>();
  readonly unitSymbol = input.required<string>();
  readonly minOrderQty = input.required<number>();
  readonly countersLeft = input.required<number>();
  readonly sending = input(false);

  readonly send = output<CounterRequest>();
  readonly cancelled = output<void>();

  protected readonly messages = MESSAGES;
  protected readonly qualityMax = QUALITY_MAX_LENGTH;
  protected readonly noteMax = NOTE_MAX_LENGTH;
  protected readonly formError = signal<string | null>(null);

  protected readonly form = new FormGroup({
    quantity: new FormControl('', { nonNullable: true, validators: [Validators.required, amountValidator] }),
    price: new FormControl('', { nonNullable: true, validators: [Validators.required, amountValidator] }),
    quality: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(QUALITY_MAX_LENGTH)] }),
    note: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(NOTE_MAX_LENGTH)] }),
  });

  private readonly values = toSignal(this.form.valueChanges.pipe(startWith(null), map(() => this.form.getRawValue())), { requireSync: true });

  protected readonly moq = computed(() => formatQuantity(this.minOrderQty(), this.unitSymbol()));
  protected readonly belowMoq = computed(() => {
    const quantity = this.amount(this.values().quantity);
    return quantity !== null && quantity < this.minOrderQty();
  });
  protected readonly total = computed(() => {
    const value = totalOf(this.amount(this.values().quantity), this.amount(this.values().price));
    return value === null ? null : formatMoney(value);
  });

  ngOnInit(): void {
    const terms = this.terms();
    this.form.setValue({
      quantity: String(terms.quantity),
      price: terms.pricePerUnit === null ? '' : String(terms.pricePerUnit),
      quality: terms.quality,
      note: '',
    });
  }

  /** Puts an API error on the matching fields (or above the form). */
  showError(error: unknown): void {
    this.formError.set(applyServerErrors(this.form, error));
    focusFirstInvalid(this.host.nativeElement);
  }

  protected submit(): void {
    this.formError.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      focusFirstInvalid(this.host.nativeElement);
      return;
    }
    const value = this.form.getRawValue();
    this.send.emit({
      quantity: toAmount(value.quantity)!,
      price: toAmount(value.price)!,
      quality: value.quality.trim(),
      note: value.note.trim() || null,
    });
  }

  private amount(text: string): number | null {
    return text.trim() && !amountValidator(new FormControl(text, { nonNullable: true })) ? Number(text) : null;
  }
}
