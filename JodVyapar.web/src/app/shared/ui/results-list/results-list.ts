import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';

import { AlertBanner } from '../alert-banner/alert-banner';
import { PrimaryButton } from '../primary-button/primary-button';
import { Skeleton } from '../skeleton/skeleton';

export type ResultsStatus = 'loading' | 'ready' | 'error';

/**
 * A grid of result cards with the standard states: skeletons while loading, an error banner with
 * Retry, the `[resultsEmpty]` slot when there are no results, and "Load more" while `count` is
 * below `totalCount`. Project the cards as `<li>` elements.
 */
@Component({
  selector: 'app-results-list',
  imports: [MatButtonModule, AlertBanner, PrimaryButton, Skeleton],
  template: `
    @switch (status()) {
      @case ('loading') {
        <div class="grid" [class.three]="columns() === 3" aria-busy="true">
          <span class="jv-sr-only" role="status">{{ loadingLabel() }}</span>
          @for (card of skeletons(); track $index) {
            <app-skeleton shape="block" />
          }
        </div>
      }

      @case ('error') {
        <app-alert-banner type="error" [title]="errorTitle()">
          <p>{{ error() }}</p>
          <button mat-button type="button" class="retry" (click)="retry.emit()">Retry</button>
        </app-alert-banner>
      }

      @case ('ready') {
        @if (count() === 0) {
          <ng-content select="[resultsEmpty]" />
        } @else {
          <ul class="grid" [class.three]="columns() === 3">
            <ng-content />
          </ul>

          @if (loadMoreError(); as message) {
            <app-alert-banner type="error" title="Couldn't load more results">
              <p>{{ message }}</p>
              <button mat-button type="button" class="retry" (click)="loadMore.emit()">Retry</button>
            </app-alert-banner>
          } @else if (count() < totalCount()) {
            <div class="more">
              <app-primary-button label="Load more" loadingLabel="Loading…" [loading]="loadingMore()" (click)="loadMore.emit()" />
            </div>
          }
        }
      }
    }
  `,
  styleUrl: './results-list.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ResultsList {
  readonly status = input.required<ResultsStatus>();
  /** Results shown so far. */
  readonly count = input.required<number>();
  readonly totalCount = input(0);
  readonly error = input<string | null>(null);
  readonly errorTitle = input("Couldn't load results");
  readonly loadingLabel = input('Loading results…');
  readonly loadingMore = input(false);
  readonly loadMoreError = input<string | null>(null);
  /** Columns from the md breakpoint (2 beside a filter panel, 3 full width). */
  readonly columns = input<2 | 3>(2);

  readonly retry = output<void>();
  readonly loadMore = output<void>();

  protected readonly skeletons = () => Array.from({ length: this.columns() === 3 ? 3 : 4 });
}
