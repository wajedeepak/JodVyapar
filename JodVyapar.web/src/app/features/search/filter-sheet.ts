import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_BOTTOM_SHEET_DATA, MatBottomSheet, MatBottomSheetRef } from '@angular/material/bottom-sheet';
import { MatIcon } from '@angular/material/icon';
import { Observable } from 'rxjs';

import { FilterValues, SearchFiltersForm } from './search-filters-form';

export interface FilterSheetData {
  filters: FilterValues;
  priceLabel: string;
}

/**
 * The phone version of the filter panel: SearchFiltersForm in a bottom sheet. Dismisses with the new
 * filters on Apply (or Clear all), or with nothing when closed.
 */
@Component({
  selector: 'app-filter-sheet',
  imports: [MatButtonModule, MatIcon, SearchFiltersForm],
  template: `
    <div class="header">
      <h2 id="filter-sheet-title">Filters</h2>
      <button mat-icon-button type="button" aria-label="Close filters" (click)="ref.dismiss()">
        <mat-icon aria-hidden="true">close</mat-icon>
      </button>
    </div>
    <app-search-filters-form [filters]="data.filters" [priceLabel]="data.priceLabel" (apply)="ref.dismiss($event)" />
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
      padding: var(--jv-space-2) 0 var(--jv-space-4);
    }
    .header {
      display: flex;
      align-items: center;
      justify-content: space-between;
    }
    h2 {
      font-size: var(--jv-font-size-lg);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { role: 'dialog', 'aria-labelledby': 'filter-sheet-title' },
})
export class FilterSheet {
  protected readonly ref = inject<MatBottomSheetRef<FilterSheet, FilterValues>>(MatBottomSheetRef);
  protected readonly data = inject<FilterSheetData>(MAT_BOTTOM_SHEET_DATA);
}

/** Opens the filter sheet; emits the chosen filters, or undefined when closed without applying. */
export function openFilterSheet(sheet: MatBottomSheet, data: FilterSheetData): Observable<FilterValues | undefined> {
  return sheet.open<FilterSheet, FilterSheetData, FilterValues>(FilterSheet, { data }).afterDismissed();
}
