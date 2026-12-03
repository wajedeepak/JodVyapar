import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';

import { DealsService } from '../../core/deals/deals.service';
import { fileNameFrom, saveBlob } from '../../core/files/download';
import { errorMessage } from '../../core/forms/form-errors';

/**
 * "Download summary (PDF)" for a Finalized deal: both parties and admins (the API checks). The PDF is fetched with
 * the sign-in token and saved as JodVyapar-Deal-JV-000123.pdf; a failure shows a snackbar.
 */
@Component({
  selector: 'app-summary-pdf-button',
  imports: [MatButtonModule, MatIcon, MatProgressSpinnerModule],
  template: `
    <button mat-stroked-button type="button" [disabled]="downloading()" [attr.aria-busy]="downloading()" (click)="download()">
      @if (downloading()) {
        <mat-spinner diameter="18" strokeWidth="2" aria-hidden="true" />
      } @else {
        <mat-icon aria-hidden="true">picture_as_pdf</mat-icon>
      }
      {{ downloading() ? 'Preparing PDF…' : 'Download summary (PDF)' }}
    </button>
  `,
  styles: `
    mat-spinner {
      display: inline-block;
      margin-right: var(--jv-space-2);
      vertical-align: middle;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SummaryPdfButton {
  private readonly deals = inject(DealsService);
  private readonly snackBar = inject(MatSnackBar);

  readonly dealId = input.required<string>();
  readonly dealNumber = input.required<string>();

  protected readonly downloading = signal(false);

  protected download(): void {
    this.downloading.set(true);
    this.deals.summaryPdf(this.dealId()).subscribe({
      next: (response) => {
        this.downloading.set(false);
        if (response.body) {
          saveBlob(response.body, fileNameFrom(response, `JodVyapar-Deal-${this.dealNumber()}.pdf`));
        }
      },
      error: (err: unknown) => {
        this.downloading.set(false);
        const message =
          err instanceof HttpErrorResponse && err.status === 404
            ? 'The summary is only available for finalized deals.'
            : `Couldn't download the summary. ${errorMessage(err)}`;
        this.snackBar.open(message, 'OK', { duration: 6000 });
      },
    });
  }
}
