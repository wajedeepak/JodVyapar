import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { filter } from 'rxjs';

import { roleWord } from '../../core/deals/deal-format';
import { DealDetail, OUTCOME_REASON_MAX_LENGTH } from '../../core/deals/deal.models';
import { DealsService } from '../../core/deals/deals.service';
import { firstErrorMessage } from '../../core/forms/form-errors';
import { AlertBanner, OutcomeChip, PrimaryButton, askReason, confirm } from '../../shared/ui';

type Busy = 'completed' | 'fellThrough' | null;

/**
 * "Did this deal go through?" on a Finalized deal: the outcome chip, who reported it and the reason, and
 * "Mark as completed" / "Mark as fell through" (with a reason). Either party can set it and change it later;
 * the last report wins. Emits the updated deal.
 */
@Component({
  selector: 'app-deal-outcome',
  imports: [DatePipe, MatButtonModule, MatIcon, AlertBanner, OutcomeChip, PrimaryButton],
  template: `
    <div class="head">
      <h2 id="outcome-heading">Did this deal go through?</h2>
      <app-outcome-chip [outcome]="outcome().status" />
    </div>

    @if (outcome().status === 'None') {
      <p class="muted">Once the goods are delivered and paid for, or if the deal falls through, mark it here.</p>
    } @else {
      <p>
        @if (outcome().isMine) {
          You marked this deal as <strong>{{ statusWord() }}</strong>
        } @else {
          The {{ setByWord() }} marked this deal as <strong>{{ statusWord() }}</strong>
        }
        @if (outcome().setAt; as at) {
          on {{ at | date: 'd MMM y' }}.
        }
      </p>
      @if (outcome().reason; as reason) {
        <p class="reason"><span class="muted">Reason:</span> {{ reason }}</p>
      }
    }

    @if (error(); as message) {
      <app-alert-banner type="error">{{ message }}</app-alert-banner>
    }

    @if (outcome().canSet) {
      <div class="actions">
        @if (outcome().status !== 'Completed') {
          <app-primary-button
            label="Mark as completed"
            loadingLabel="Saving…"
            [loading]="busy() === 'completed'"
            [disabled]="busy() !== null"
            (click)="markCompleted()"
          />
        }
        @if (outcome().status !== 'FellThrough') {
          <button mat-stroked-button type="button" [disabled]="busy() !== null" (click)="markFellThrough()">
            Mark as fell through
          </button>
        }
      </div>
      <p class="muted small"><mat-icon aria-hidden="true">info</mat-icon>Either of you can update this. The latest answer is kept.</p>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
    }
    .head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--jv-space-2);
    }
    h2 {
      font-size: var(--jv-font-size-lg);
    }
    .muted {
      color: var(--jv-color-text-muted);
    }
    .small {
      display: flex;
      align-items: center;
      gap: var(--jv-space-1);
      font-size: var(--jv-font-size-sm);

      mat-icon {
        width: var(--jv-icon-size-sm);
        height: var(--jv-icon-size-sm);
        font-size: var(--jv-icon-size-sm);
      }
    }
    .reason {
      overflow-wrap: anywhere;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--jv-space-3);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { role: 'region', 'aria-labelledby': 'outcome-heading' },
})
export class DealOutcomePanel {
  private readonly deals = inject(DealsService);
  private readonly dialog = inject(MatDialog);

  readonly deal = input.required<DealDetail>();
  readonly updated = output<{ deal: DealDetail; message: string }>();

  protected readonly busy = signal<Busy>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly outcome = computed(() => this.deal().outcome);
  protected readonly statusWord = computed(() => (this.outcome().status === 'Completed' ? 'completed' : 'fell through'));
  protected readonly setByWord = computed(() => {
    const setBy = this.outcome().setBy;
    return setBy ? roleWord(setBy) : 'other party';
  });

  protected markCompleted(): void {
    const change = this.outcome().status !== 'None';
    const ask = change
      ? confirm(this.dialog, {
          title: 'Mark the deal as completed?',
          message: 'This replaces the current answer. The other party will see it.',
          confirmLabel: 'Mark as completed',
        }).pipe(filter(Boolean))
      : null;
    const save = () => this.save('completed', null, 'Thanks. The deal is marked as completed.');
    if (ask) {
      ask.subscribe(save);
    } else {
      save();
    }
  }

  protected markFellThrough(): void {
    askReason(this.dialog, {
      title: 'Mark the deal as fell through?',
      message: "Tell us briefly what happened. The other party will see this. Don't include phone numbers, emails or names.",
      reasonLabel: 'What happened',
      confirmLabel: 'Mark as fell through',
      maxLength: OUTCOME_REASON_MAX_LENGTH,
    }).subscribe((reason) => this.save('fellThrough', reason, 'Thanks. The deal is marked as fell through.'));
  }

  private save(busy: Exclude<Busy, null>, reason: string | null, message: string): void {
    this.busy.set(busy);
    this.error.set(null);
    this.deals.setOutcome(this.deal().id, busy === 'completed' ? 'Completed' : 'FellThrough', reason).subscribe({
      next: (deal) => {
        this.busy.set(null);
        this.updated.emit({ deal, message });
      },
      error: (err: unknown) => {
        this.busy.set(null);
        this.error.set(firstErrorMessage(err));
      },
    });
  }
}
