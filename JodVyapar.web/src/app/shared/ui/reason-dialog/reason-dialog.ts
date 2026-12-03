import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Observable, filter } from 'rxjs';

export interface ReasonDialogData {
  title: string;
  message: string;
  confirmLabel: string;
  reasonLabel?: string;
  /** Default 200, matching the API. */
  maxLength?: number;
  /** Red confirm button for actions that take something away (suspend, hide). */
  destructive?: boolean;
}

/**
 * A confirmation that needs a reason (suspend a user, hide a product). Open it with `askReason(dialog, data)`,
 * which emits the trimmed reason only when the user confirmed. Cancel, Esc and the backdrop mean no.
 */
@Component({
  selector: 'app-reason-dialog',
  imports: [ReactiveFormsModule, MatButtonModule, MatDialogModule, MatFormFieldModule, MatInputModule],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <form (submit)="confirm($event)" novalidate>
      <mat-dialog-content>
        <p class="message">{{ data.message }}</p>
        <mat-form-field>
          <mat-label>{{ data.reasonLabel ?? 'Reason' }}</mat-label>
          <textarea matInput rows="3" [maxlength]="max" [formControl]="reason" cdkFocusInitial></textarea>
          <mat-hint align="end">{{ reason.value.length }} / {{ max }}</mat-hint>
          @if (showError()) {
            <mat-error>Please give a reason.</mat-error>
          }
        </mat-form-field>
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" [mat-dialog-close]="undefined">Cancel</button>
        <button mat-flat-button type="submit" [class.destructive]="data.destructive">{{ data.confirmLabel }}</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: `
    .message {
      margin-bottom: var(--jv-space-3);
      color: var(--jv-color-text-muted);
    }
    mat-form-field {
      width: 100%;
    }
    .destructive {
      --mat-button-filled-container-color: var(--jv-color-error);
    }
  `,
  changeDetection: ChangeDetectionStrategy.Default,
})
export class ReasonDialog {
  protected readonly data = inject<ReasonDialogData>(MAT_DIALOG_DATA);
  private readonly ref = inject<MatDialogRef<ReasonDialog, string>>(MatDialogRef);

  protected readonly max = this.data.maxLength ?? 200;
  protected readonly reason = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(this.max)] });
  protected readonly showError = signal(false);

  protected confirm(event: Event): void {
    event.preventDefault();
    const value = this.reason.value.trim();
    if (!value) {
      this.reason.markAsTouched();
      this.reason.setErrors({ required: true });
      this.showError.set(true);
      return;
    }
    this.ref.close(value);
  }
}

/** Opens a ReasonDialog; emits the reason only if the user confirmed. */
export function askReason(dialog: MatDialog, data: ReasonDialogData): Observable<string> {
  return dialog
    .open<ReasonDialog, ReasonDialogData, string>(ReasonDialog, { data, width: 'min(var(--jv-card-width), 95vw)' })
    .afterClosed()
    .pipe(filter((reason): reason is string => !!reason));
}
