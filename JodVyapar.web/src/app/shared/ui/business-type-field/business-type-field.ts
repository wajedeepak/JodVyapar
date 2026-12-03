import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';

import { controlError } from '../../../core/forms/form-errors';
import { BUSINESS_TYPES } from '../../../core/profile/profile.models';

/**
 * "Type of business" select (Farmer or FPO, Individual, Company, Other), bound to a FormControl<string>. Farmers
 * get a hint that they can verify with a land record or FPO certificate instead of a GSTIN.
 */
@Component({
  selector: 'app-business-type-field',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatSelectModule],
  template: `
    <mat-form-field>
      <mat-label>Type of business</mat-label>
      <mat-select [formControl]="control()">
        @for (type of types; track type.value) {
          <mat-option [value]="type.value">{{ type.label }}</mat-option>
        }
      </mat-select>
      @if (hint(); as text) {
        <mat-hint>{{ text }}</mat-hint>
      }
      <mat-error>{{ error() }}</mat-error>
    </mat-form-field>
  `,
  styles: `
    :host {
      display: block;
    }
    mat-form-field {
      width: 100%;
    }
  `,
  // Default change detection: error text depends on FormControl state, which is not a signal.
  changeDetection: ChangeDetectionStrategy.Default,
})
export class BusinessTypeField {
  readonly control = input.required<FormControl<string>>();
  readonly requiredMessage = input('Please choose your type of business.');

  protected readonly types = BUSINESS_TYPES;

  protected hint(): string | null {
    return this.control().value === 'Farmer'
      ? 'No GSTIN? You can verify your farm with a land record or an FPO certificate from your profile.'
      : null;
  }

  protected error(): string | null {
    return controlError(this.control(), { required: this.requiredMessage() });
  }
}
