import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { catchError, of } from 'rxjs';

import { Category, ReferenceDataService } from '../../core/reference/reference-data.service';
import { SearchFilters } from '../../core/search/search.models';
import { CategoryFields, PrimaryButton, StateCityFields } from '../../shared/ui';

/** The filter part of SearchFilters (text and sort live elsewhere on the page). */
export type FilterValues = Pick<SearchFilters, 'categoryId' | 'stateId' | 'cityId' | 'priceMin' | 'priceMax'>;

export const NO_FILTERS: FilterValues = { categoryId: '', stateId: '', cityId: '', priceMin: null, priceMax: null };

/** Splits a stored categoryId (a category or a subcategory) into the two selects. */
export function splitCategory(categories: Category[], categoryId: string): { parent: string; sub: string } {
  if (!categoryId) {
    return { parent: '', sub: '' };
  }
  if (categories.some((c) => c.id === categoryId)) {
    return { parent: categoryId, sub: '' };
  }
  const parent = categories.find((c) => c.children.some((child) => child.id === categoryId));
  return parent ? { parent: parent.id, sub: categoryId } : { parent: '', sub: '' };
}

function toAmount(value: string): number | null {
  const n = Number(value);
  return value.trim() !== '' && Number.isFinite(n) && n > 0 ? n : null;
}

/**
 * Category then subcategory, state then city, and a price (or budget) range. Starts from `filters`
 * and emits the chosen values on Apply; nothing changes the search until then. Used in the desktop
 * side panel and in the mobile bottom sheet (FilterSheet).
 */
@Component({
  selector: 'app-search-filters-form',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
    CategoryFields,
    StateCityFields,
    PrimaryButton,
  ],
  template: `
    @if (ready()) {
      <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="filters">
        <fieldset>
          <legend>Category</legend>
          <app-category-fields [parentControl]="form.controls.parent" [categoryControl]="form.controls.sub" />
        </fieldset>

        <fieldset>
          <legend>Location</legend>
          <app-state-city-fields [stateControl]="form.controls.state" [cityControl]="form.controls.city" />
        </fieldset>

        <fieldset>
          <legend>{{ priceLabel() }} per unit (₹)</legend>
          <div class="price">
            <mat-form-field>
              <mat-label>Min</mat-label>
              <input matInput type="number" inputmode="decimal" min="0" [formControl]="form.controls.priceMin" />
            </mat-form-field>
            <mat-form-field>
              <mat-label>Max</mat-label>
              <input
                matInput
                type="number"
                inputmode="decimal"
                min="0"
                [formControl]="form.controls.priceMax"
                [attr.aria-describedby]="rangeError() ? 'price-range-error' : null"
              />
            </mat-form-field>
          </div>
          @if (rangeError(); as message) {
            <p id="price-range-error" class="jv-field-error" role="alert">{{ message }}</p>
          }
        </fieldset>

        <div class="actions">
          <app-primary-button type="submit" label="Apply filters" [fullWidth]="true" />
          <button mat-button type="button" (click)="clearAll()">Clear all</button>
        </div>
      </form>
    } @else {
      <p class="loading" role="status">
        <mat-spinner diameter="18" strokeWidth="2" aria-hidden="true" />
        Loading filters…
      </p>
    }
  `,
  styles: `
    .filters {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-5);
    }
    fieldset {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      margin: 0;
      padding: 0;
      border: 0;
      min-width: 0;
    }
    legend {
      margin-bottom: var(--jv-space-2);
      padding: 0;
      font-size: var(--jv-font-size-sm);
      font-weight: var(--jv-font-weight-semibold);
    }
    /* Always one column here: the panel is narrow on desktop. */
    app-category-fields,
    app-state-city-fields {
      grid-template-columns: minmax(0, 1fr);
    }
    .price {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: var(--jv-space-3);
    }
    mat-form-field {
      width: 100%;
    }
    .actions {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-2);
    }
    .loading {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SearchFiltersForm implements OnInit {
  private readonly referenceData = inject(ReferenceDataService);
  private readonly destroyRef = inject(DestroyRef);

  readonly filters = input<FilterValues>(NO_FILTERS);
  /** "Price" for products, "Budget" for requirements. */
  readonly priceLabel = input('Price');

  readonly apply = output<FilterValues>();

  protected readonly ready = signal(false);
  protected readonly rangeError = signal<string | null>(null);

  protected readonly form = new FormGroup({
    parent: new FormControl('', { nonNullable: true }),
    sub: new FormControl('', { nonNullable: true }),
    state: new FormControl('', { nonNullable: true }),
    city: new FormControl('', { nonNullable: true }),
    priceMin: new FormControl('', { nonNullable: true }),
    priceMax: new FormControl('', { nonNullable: true }),
  });

  ngOnInit(): void {
    const start = this.filters();
    this.form.patchValue({
      state: start.stateId,
      city: start.cityId,
      priceMin: start.priceMin?.toString() ?? '',
      priceMax: start.priceMax?.toString() ?? '',
    });

    // The selects keep values set before they load, so resolve the category first.
    this.referenceData
      .getCategories()
      .pipe(
        catchError(() => of<Category[]>([])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((categories) => {
        const { parent, sub } = splitCategory(categories, start.categoryId);
        this.form.patchValue({ parent, sub });
        this.ready.set(true);
      });
  }

  protected submit(): void {
    const value = this.form.getRawValue();
    const priceMin = toAmount(value.priceMin);
    const priceMax = toAmount(value.priceMax);
    if (priceMin !== null && priceMax !== null && priceMax < priceMin) {
      this.rangeError.set(`Maximum ${this.priceLabel().toLowerCase()} can't be less than the minimum.`);
      return;
    }

    this.rangeError.set(null);
    this.apply.emit({
      categoryId: value.sub || value.parent,
      stateId: value.state,
      cityId: value.state ? value.city : '',
      priceMin,
      priceMax,
    });
  }

  protected clearAll(): void {
    this.rangeError.set(null);
    this.form.reset();
    this.apply.emit(NO_FILTERS);
  }
}
