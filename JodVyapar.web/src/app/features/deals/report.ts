import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatBottomSheet } from '@angular/material/bottom-sheet';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { MatSnackBar } from '@angular/material/snack-bar';

import { DEAL_ERROR_CODES, REPORT_DETAILS_MAX_LENGTH, REPORT_REASONS, ReportReason, ReportTargetType } from '../../core/deals/deal.models';
import { DealsService, problemCode } from '../../core/deals/deals.service';
import { errorMessage } from '../../core/forms/form-errors';
import { injectOverlay, openResponsive } from '../../core/layout/responsive-overlay';
import { AlertBanner, PrimaryButton } from '../../shared/ui';

interface ReportTarget {
  targetType: ReportTargetType;
  targetId: string;
}

/** "Report" form: a reason (required) and optional details. Closes with true once the report is saved. */
@Component({
  selector: 'app-report-sheet',
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, MatRadioModule, AlertBanner, PrimaryButton],
  template: `
    <div class="header">
      <h2 id="report-title">Report this {{ overlay.data.targetType === 'Deal' ? 'deal' : 'product' }}</h2>
      <button mat-icon-button type="button" aria-label="Close" (click)="overlay.close()">
        <mat-icon aria-hidden="true">close</mat-icon>
      </button>
    </div>
    <p class="intro">Our team reviews every report. The other party isn't told who reported.</p>

    @if (formError(); as message) {
      <app-alert-banner type="error">{{ message }}</app-alert-banner>
    }

    <form (submit)="submit($event)" novalidate class="form">
      <mat-radio-group class="reasons" aria-labelledby="report-reason-label" [formControl]="reason">
        <span id="report-reason-label" class="label">Reason</span>
        @for (option of reasons; track option.value) {
          <mat-radio-button [value]="option.value">{{ option.label }}</mat-radio-button>
        }
      </mat-radio-group>
      @if (showReasonError()) {
        <p class="field-error" role="alert">Please choose a reason.</p>
      }

      <mat-form-field>
        <mat-label>Details (optional)</mat-label>
        <textarea matInput rows="3" [maxlength]="detailsMax" [formControl]="details"></textarea>
        <mat-hint align="end">{{ details.value.length }} / {{ detailsMax }}</mat-hint>
      </mat-form-field>

      <div class="actions">
        <button mat-button type="button" (click)="overlay.close()">Cancel</button>
        <app-primary-button type="submit" label="Send report" loadingLabel="Sending…" [loading]="sending()" />
      </div>
    </form>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      width: min(var(--jv-card-width), 100%);
      padding: var(--jv-space-4) var(--jv-space-4) var(--jv-space-5);
    }
    .header {
      display: flex;
      align-items: center;
      justify-content: space-between;
    }
    h2 {
      font-size: var(--jv-font-size-lg);
    }
    .intro {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
    .form {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
    }
    .reasons {
      display: flex;
      flex-direction: column;
    }
    .label {
      font-size: var(--jv-font-size-sm);
      font-weight: var(--jv-font-weight-semibold);
    }
    .field-error {
      color: var(--jv-color-error);
      font-size: var(--jv-font-size-xs);
    }
    mat-form-field {
      width: 100%;
    }
    .actions {
      display: flex;
      justify-content: flex-end;
      gap: var(--jv-space-2);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { role: 'dialog', 'aria-labelledby': 'report-title' },
})
export class ReportSheet {
  protected readonly overlay = injectOverlay<ReportTarget, boolean>();
  private readonly deals = inject(DealsService);

  protected readonly reasons = REPORT_REASONS;
  protected readonly detailsMax = REPORT_DETAILS_MAX_LENGTH;
  protected readonly reason = new FormControl<ReportReason | null>(null, { validators: [Validators.required] });
  protected readonly details = new FormControl('', { nonNullable: true, validators: [Validators.maxLength(REPORT_DETAILS_MAX_LENGTH)] });
  protected readonly sending = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly showReasonError = signal(false);

  protected submit(event: Event): void {
    event.preventDefault();
    this.formError.set(null);
    const reason = this.reason.value;
    this.showReasonError.set(!reason);
    if (!reason) {
      return;
    }

    this.sending.set(true);
    this.deals.report(this.overlay.data.targetType, this.overlay.data.targetId, reason, this.details.value.trim() || null).subscribe({
      next: () => this.overlay.close(true),
      error: (err: unknown) => {
        this.sending.set(false);
        if (problemCode(err) === DEAL_ERROR_CODES.reportExists) {
          this.overlay.close(true);
          return;
        }
        this.formError.set(err instanceof HttpErrorResponse && err.status === 404 ? "This can't be reported any more." : errorMessage(err));
      },
    });
  }
}

/** A quiet "Report" button that opens {@link ReportSheet} and thanks the user with a snackbar. */
@Component({
  selector: 'app-report-button',
  imports: [MatButtonModule, MatIcon],
  template: `
    <button mat-button type="button" class="report" (click)="open()">
      <mat-icon aria-hidden="true">flag</mat-icon>
      Report
    </button>
  `,
  styles: `
    .report {
      color: var(--jv-color-text-muted);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportButton {
  private readonly dialog = inject(MatDialog);
  private readonly sheet = inject(MatBottomSheet);
  private readonly snackBar = inject(MatSnackBar);

  readonly targetType = input.required<ReportTargetType>();
  readonly targetId = input.required<string>();

  protected open(): void {
    openResponsive<ReportTarget, boolean>(this.dialog, this.sheet, ReportSheet, {
      targetType: this.targetType(),
      targetId: this.targetId(),
    }).subscribe((sent) => {
      if (sent) {
        this.snackBar.open('Thanks. Our team will review your report.', 'OK', { duration: 5000 });
      }
    });
  }
}
