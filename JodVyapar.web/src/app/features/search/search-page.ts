import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatBottomSheet } from '@angular/material/bottom-sheet';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router } from '@angular/router';
import {
  Observable,
  Subject,
  catchError,
  combineLatest,
  debounceTime,
  distinctUntilChanged,
  filter,
  map,
  of,
  switchMap,
} from 'rxjs';

import { errorMessage } from '../../core/forms/form-errors';
import { formatMoneyRange } from '../../core/listings/listing-format';
import { Category, City, ReferenceDataService, State, Unit } from '../../core/reference/reference-data.service';
import { activeFilterCount, filtersFromParams, filtersToParams, hasSearchInput, sameFilters } from '../../core/search/search-filters';
import { PublicSearchResult } from '../../core/public/public-catalog.models';
import { PublicCatalogService } from '../../core/public/public-catalog.service';
import { ProductCard, PublicProductCard, SEARCH_QUERY_MAX_LENGTH, SearchFilters, SearchResult, SearchSort } from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { EmptyState, PageHeader, ResultsList, ResultsStatus } from '../../shared/ui';
import { openFilterSheet } from './filter-sheet';
import { ProductResultCard, PublicResultCard } from './result-cards';
import { FilterValues, SearchFiltersForm } from './search-filters-form';

const TEXT_DEBOUNCE_MS = 400;

type FilterChipKey = 'category' | 'location' | 'price';

interface FilterChip {
  key: FilterChipKey;
  label: string;
}

interface Request {
  filters: SearchFilters;
  page: number;
}

/** A page from the buyer search (scored) or the public browse (no scores). */
type ResultPage = SearchResult | PublicSearchResult;

type Outcome = { request: Request; result: ResultPage } | { request: Request; error: string };

/** "Price ₹100 – ₹500", "Price from ₹100" or "Price up to ₹500", plus " per kg" with a price unit ("Price per kg" alone). */
export function priceChipLabel(min: number | null, max: number | null, unitSymbol?: string | null): string {
  const per = unitSymbol ? ` per ${unitSymbol}` : '';
  if (min !== null && max !== null) {
    return `Price ${formatMoneyRange(min, max)}${per}`;
  }
  if (min === null && max === null) {
    return `Price${per}`;
  }
  return (min !== null ? `Price from ${formatMoneyRange(min, null)}` : `Price up to ${formatMoneyRange(max, null)}`) + per;
}

/** "2 results hidden: different unit type" (null when nothing was hidden). */
export function hiddenByUnitText(count: number): string | null {
  if (count <= 0) {
    return null;
  }
  return `${count} ${count === 1 ? 'result' : 'results'} hidden: different unit type`;
}

/**
 * /search: buyer product search (the route and the API both need the held Buyer role). Text and filters
 * live in the URL, so results can be refreshed and shared. With no text and no filters there is nothing
 * to search for, so it shows a "Search for what you need" prompt instead of calling the API.
 *
 * /browse (route data `browse: true`): the same page over the public catalogue, for visitors and sellers: no match
 * scores, sort "Relevance" or "Newest", read-only cards, and with no text and no filters it lists the newest products.
 */
@Component({
  selector: 'app-search-page',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatChipsModule,
    MatFormFieldModule,
    MatIcon,
    MatInputModule,
    MatSelectModule,
    EmptyState,
    PageHeader,
    ResultsList,
    ProductResultCard,
    PublicResultCard,
    SearchFiltersForm,
  ],
  templateUrl: './search-page.html',
  styleUrl: './search-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SearchPage {
  private readonly search = inject(SearchService);
  private readonly catalog = inject(PublicCatalogService);
  private readonly referenceData = inject(ReferenceDataService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly sheet = inject(MatBottomSheet);

  protected readonly maxLength = SEARCH_QUERY_MAX_LENGTH;
  /** The public browse (no scores; an empty search lists the newest) instead of the buyer search. */
  protected readonly isBrowse = this.route.snapshot.data['browse'] === true;

  protected readonly filters = toSignal(
    this.route.queryParamMap.pipe(map(filtersFromParams), distinctUntilChanged(sameFilters)),
    { requireSync: true },
  );
  protected readonly filterCount = computed(() => activeFilterCount(this.filters()));
  protected readonly hasInput = computed(() => hasSearchInput(this.filters()));
  protected readonly filterValues = computed<FilterValues>(() => {
    const { categoryId, stateId, cityId, priceMin, priceMax, priceUnitId } = this.filters();
    return { categoryId, stateId, cityId, priceMin, priceMax, priceUnitId };
  });
  /** Changes when the filters change, so the side panel restarts from the URL (e.g. after a chip is removed). */
  protected readonly panelKey = computed(() => JSON.stringify(this.filterValues()));

  protected readonly text = new FormControl('', { nonNullable: true });

  protected readonly status = signal<ResultsStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly loadingMore = signal(false);
  protected readonly loadMoreError = signal<string | null>(null);
  protected readonly products = signal<PublicProductCard[]>([]);
  protected readonly lastResult = signal<ResultPage | null>(null);

  protected readonly count = computed(() => this.products().length);
  protected readonly totalCount = computed(() => this.lastResult()?.totalCount ?? 0);
  protected readonly hiddenNote = computed(() => hiddenByUnitText(this.lastResult()?.hiddenByUnitCount ?? 0));
  protected readonly resultSummary = computed(() => {
    const total = this.totalCount();
    return total === 1 ? '1 result' : `${total} results`;
  });

  protected readonly chips = toSignal(
    toObservable(this.filters).pipe(switchMap((filters) => this.chipsFor(filters))),
    { initialValue: [] as FilterChip[] },
  );

  private readonly requests = new Subject<Request>();

  constructor() {
    this.requests
      .pipe(
        switchMap((request) =>
          this.fetch(request).pipe(
            map((result): Outcome => ({ request, result })),
            catchError((err: unknown) => of<Outcome>({ request, error: errorMessage(err) })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => this.show(outcome));

    // New filters start again at page 1.
    toObservable(this.filters)
      .pipe(takeUntilDestroyed())
      .subscribe((filters) => {
        this.text.setValue(filters.q, { emitEvent: false });
        this.start(filters);
      });

    // Typing searches after a short pause; Enter searches straight away (submitText).
    this.text.valueChanges
      .pipe(
        debounceTime(TEXT_DEBOUNCE_MS),
        map((value) => value.trim()),
        filter((q) => q !== this.filters().q.trim()),
        takeUntilDestroyed(),
      )
      .subscribe((q) => this.navigate({ ...this.filters(), q }, true));
  }

  /** A plain form (no FormGroup), so the native submit event is used; prevent the page reload. */
  protected submitText(event: Event): void {
    event.preventDefault();
    const q = this.text.value.trim();
    if (q !== this.filters().q.trim()) {
      this.navigate({ ...this.filters(), q });
    }
  }

  protected clearText(): void {
    this.text.setValue('', { emitEvent: false });
    this.navigate({ ...this.filters(), q: '' });
  }

  protected applyFilters(values: FilterValues): void {
    this.navigate({ ...this.filters(), ...values });
  }

  protected openFilters(): void {
    openFilterSheet(this.sheet, { filters: this.filterValues() }).subscribe((values) => {
      if (values) {
        this.applyFilters(values);
      }
    });
  }

  protected removeChip(key: FilterChipKey): void {
    const filters = this.filters();
    switch (key) {
      case 'category':
        this.navigate({ ...filters, categoryId: '' });
        break;
      case 'location':
        this.navigate({ ...filters, stateId: '', cityId: '' });
        break;
      case 'price':
        this.navigate({ ...filters, priceMin: null, priceMax: null, priceUnitId: '' });
        break;
    }
  }

  /** Clears the text and every filter (keeps the sort). */
  protected clearAll(): void {
    this.text.setValue('', { emitEvent: false });
    this.navigate({ ...this.filters(), q: '', categoryId: '', stateId: '', cityId: '', priceMin: null, priceMax: null, priceUnitId: '' });
  }

  /** "Show all units": drops the price unit, so products in other unit types come back. */
  protected clearPriceUnit(): void {
    this.navigate({ ...this.filters(), priceUnitId: '' });
  }

  protected setSort(sort: SearchSort): void {
    this.navigate({ ...this.filters(), sort });
  }

  protected reload(): void {
    this.start(this.filters());
  }

  protected loadMore(): void {
    const last = this.lastResult();
    if (!last || this.loadingMore()) {
      return;
    }
    this.loadingMore.set(true);
    this.loadMoreError.set(null);
    // A failed "load more" retries the same page.
    const page = last.page + 1;
    this.requests.next({ filters: this.filters(), page });
  }

  private start(filters: SearchFilters): void {
    this.loadError.set(null);
    this.loadingMore.set(false);
    this.loadMoreError.set(null);
    if (!this.isBrowse && !hasSearchInput(filters)) {
      // Nothing to search for: show the prompt (the API would return an empty page anyway).
      this.products.set([]);
      this.lastResult.set(null);
      this.status.set('ready');
      return;
    }
    this.status.set('loading');
    this.requests.next({ filters, page: 1 });
  }

  private fetch({ filters, page }: Request): Observable<ResultPage> {
    return this.isBrowse ? this.catalog.search(filters, page) : this.search.searchProducts(filters, page);
  }

  /** A buyer search result with its match (null on the browse page, whose cards have none). */
  protected scored(product: PublicProductCard): ProductCard | null {
    return 'match' in product ? (product as ProductCard) : null;
  }

  private show(outcome: Outcome): void {
    const { request } = outcome;
    if ('error' in outcome) {
      if (request.page === 1) {
        this.loadError.set(outcome.error);
        this.status.set('error');
      } else {
        this.loadingMore.set(false);
        this.loadMoreError.set(outcome.error);
      }
      return;
    }

    const { result } = outcome;
    const append = request.page > 1;
    this.products.update((current) => (append ? [...current, ...result.items] : result.items));
    this.lastResult.set(result);
    this.loadingMore.set(false);
    this.status.set('ready');
  }

  private navigate(filters: SearchFilters, replaceUrl = false): void {
    this.router.navigate([], { relativeTo: this.route, queryParams: filtersToParams(filters), replaceUrl });
  }

  /** Readable, removable chips for the active filters (names come from the cached reference data). */
  private chipsFor(filters: SearchFilters): Observable<FilterChip[]> {
    if (!activeFilterCount(filters)) {
      return of([]);
    }
    return combineLatest({
      categories: this.referenceData.getCategories().pipe(catchError(() => of<Category[]>([]))),
      states: this.referenceData.getStates().pipe(catchError(() => of<State[]>([]))),
      cities: filters.stateId ? this.referenceData.getCities(filters.stateId).pipe(catchError(() => of<City[]>([]))) : of<City[]>([]),
      units: filters.priceUnitId ? this.referenceData.getUnits().pipe(catchError(() => of<Unit[]>([]))) : of<Unit[]>([]),
    }).pipe(
      map(({ categories, states, cities, units }) => {
        const chips: FilterChip[] = [];
        if (filters.categoryId) {
          const parent = categories.find((c) => c.id === filters.categoryId);
          const sub = categories.flatMap((c) => c.children).find((c) => c.id === filters.categoryId);
          chips.push({ key: 'category', label: parent?.name ?? sub?.name ?? 'Category' });
        }
        if (filters.stateId) {
          const state = states.find((s) => s.id === filters.stateId)?.name ?? 'State';
          const city = cities.find((c) => c.id === filters.cityId)?.name;
          chips.push({ key: 'location', label: city ? `${city}, ${state}` : state });
        }
        if (filters.priceMin !== null || filters.priceMax !== null || filters.priceUnitId) {
          const unit = units.find((u) => u.id === filters.priceUnitId)?.symbol ?? (filters.priceUnitId ? 'unit' : null);
          chips.push({ key: 'price', label: priceChipLabel(filters.priceMin, filters.priceMax, unit) });
        }
        return chips;
      }),
    );
  }
}
