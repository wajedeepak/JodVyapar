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
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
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

import { ActiveMode } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { errorMessage } from '../../core/forms/form-errors';
import { formatMoneyRange } from '../../core/listings/listing-format';
import { Category, City, ReferenceDataService, State } from '../../core/reference/reference-data.service';
import { activeFilterCount, filtersFromParams, filtersToParams, hasSearchInput, sameFilters } from '../../core/search/search-filters';
import {
  ProductCard,
  RequirementCard,
  SEARCH_QUERY_MAX_LENGTH,
  SearchFilters,
  SearchResult,
  SearchSort,
} from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { EmptyState, PageHeader, ResultsList, ResultsStatus } from '../../shared/ui';
import { openFilterSheet } from './filter-sheet';
import { ProductResultCard, RequirementResultCard } from './result-cards';
import { FilterValues, SearchFiltersForm } from './search-filters-form';

const TEXT_DEBOUNCE_MS = 400;

type FilterChipKey = 'category' | 'location' | 'price';

interface FilterChip {
  key: FilterChipKey;
  label: string;
}

interface Request {
  mode: ActiveMode;
  filters: SearchFilters;
  page: number;
}

type Outcome =
  | { request: Request; result: SearchResult<ProductCard> | SearchResult<RequirementCard> }
  | { request: Request; error: string };

const COPY = {
  Buyer: {
    title: 'Find products and sellers',
    subtitle: 'Search by product, category, location and price.',
    searchLabel: 'Search products, e.g. cotton yarn',
    priceLabel: 'Price',
    forYou: 'Products that fit your active requirements. Search or add filters to look for anything else.',
    noListingsTitle: 'Post a requirement to see matches',
    noListingsMessage: "We'll match it with sellers' products. Or search above for anything you need.",
    noListingsAction: { label: 'Post a requirement', link: '/requirements/new' },
    noMatchesMessage: "As sellers list products that fit your requirements, they'll show up here. Try a search above.",
  },
  Seller: {
    title: 'Find buyer requirements',
    subtitle: 'See what buyers need and respond to the ones that fit what you sell.',
    searchLabel: 'Search requirements, e.g. corrugated boxes',
    priceLabel: 'Budget',
    forYou: 'Buyer requirements that fit your active products. Search or add filters to look for anything else.',
    noListingsTitle: 'Add a product to see matches',
    noListingsMessage: "We'll match it with what buyers are looking for. Or search above for any requirement.",
    noListingsAction: { label: 'Add a product', link: '/products/new' },
    noMatchesMessage: "As buyers post requirements that fit your products, they'll show up here. Try a search above.",
  },
} as const;

/** "₹100 – ₹500", "From ₹100" or "Up to ₹500". */
export function priceChipLabel(label: string, min: number | null, max: number | null): string {
  if (min !== null && max !== null) {
    return `${label} ${formatMoneyRange(min, max)}`;
  }
  return min !== null ? `${label} from ${formatMoneyRange(min, null)}` : `${label} up to ${formatMoneyRange(max, null)}`;
}

/**
 * /search. Follows the active mode: Buyer mode searches products (Buyer role), Seller mode searches
 * buyer requirements (Seller role); the API checks the held role either way. Text and filters live in
 * the URL, so results can be refreshed and shared. With no text and no filters it shows "Matches for
 * you" from the user's own listings.
 */
@Component({
  selector: 'app-search-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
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
    RequirementResultCard,
    SearchFiltersForm,
  ],
  templateUrl: './search-page.html',
  styleUrl: './search-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SearchPage {
  private readonly auth = inject(AuthService);
  private readonly search = inject(SearchService);
  private readonly referenceData = inject(ReferenceDataService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly sheet = inject(MatBottomSheet);

  protected readonly maxLength = SEARCH_QUERY_MAX_LENGTH;
  protected readonly mode = this.auth.activeMode;
  protected readonly copy = computed(() => COPY[this.mode() ?? 'Buyer']);

  protected readonly filters = toSignal(
    this.route.queryParamMap.pipe(map(filtersFromParams), distinctUntilChanged(sameFilters)),
    { requireSync: true },
  );
  protected readonly filterCount = computed(() => activeFilterCount(this.filters()));
  protected readonly hasInput = computed(() => hasSearchInput(this.filters()));
  protected readonly filterValues = computed<FilterValues>(() => {
    const { categoryId, stateId, cityId, priceMin, priceMax } = this.filters();
    return { categoryId, stateId, cityId, priceMin, priceMax };
  });
  /** Changes when the filters change, so the side panel restarts from the URL (e.g. after a chip is removed). */
  protected readonly panelKey = computed(() => JSON.stringify(this.filterValues()));

  protected readonly text = new FormControl('', { nonNullable: true });

  protected readonly status = signal<ResultsStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly loadingMore = signal(false);
  protected readonly loadMoreError = signal<string | null>(null);
  protected readonly products = signal<ProductCard[]>([]);
  protected readonly requirements = signal<RequirementCard[]>([]);
  protected readonly lastResult = signal<SearchResult<unknown> | null>(null);

  protected readonly count = computed(() => (this.mode() === 'Seller' ? this.requirements().length : this.products().length));
  protected readonly isForYou = computed(() => this.lastResult()?.source === 'yourListings');
  protected readonly hasOwnListings = computed(() => this.lastResult()?.hasOwnListings ?? true);
  protected readonly totalCount = computed(() => this.lastResult()?.totalCount ?? 0);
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

    // A new mode or new filters start again at page 1.
    combineLatest([toObservable(this.mode), toObservable(this.filters)])
      .pipe(takeUntilDestroyed())
      .subscribe(([mode, filters]) => {
        this.text.setValue(filters.q, { emitEvent: false });
        if (mode) {
          this.start(mode, filters);
        }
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

  protected submitText(): void {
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
    openFilterSheet(this.sheet, { filters: this.filterValues(), priceLabel: this.copy().priceLabel }).subscribe((values) => {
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
        this.navigate({ ...filters, priceMin: null, priceMax: null });
        break;
    }
  }

  /** Clears the text and every filter (keeps the sort). */
  protected clearAll(): void {
    this.text.setValue('', { emitEvent: false });
    this.navigate({ ...this.filters(), q: '', categoryId: '', stateId: '', cityId: '', priceMin: null, priceMax: null });
  }

  protected setSort(sort: SearchSort): void {
    this.navigate({ ...this.filters(), sort });
  }

  protected reload(): void {
    const mode = this.mode();
    if (mode) {
      this.start(mode, this.filters());
    }
  }

  protected loadMore(): void {
    const mode = this.mode();
    const last = this.lastResult();
    if (!mode || !last || this.loadingMore()) {
      return;
    }
    this.loadingMore.set(true);
    this.loadMoreError.set(null);
    // A failed "load more" retries the same page.
    const page = last.page + 1;
    this.requests.next({ mode, filters: this.filters(), page });
  }

  private start(mode: ActiveMode, filters: SearchFilters): void {
    this.status.set('loading');
    this.loadError.set(null);
    this.loadingMore.set(false);
    this.loadMoreError.set(null);
    this.requests.next({ mode, filters, page: 1 });
  }

  private fetch({ mode, filters, page }: Request): Observable<SearchResult<ProductCard> | SearchResult<RequirementCard>> {
    return mode === 'Buyer' ? this.search.searchProducts(filters, page) : this.search.searchRequirements(filters, page);
  }

  private show(outcome: Outcome): void {
    const { request } = outcome;
    // A response for a mode the user has since left is ignored (switchMap already drops most).
    if (request.mode !== this.mode()) {
      return;
    }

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
    if (request.mode === 'Buyer') {
      const items = result.items as ProductCard[];
      this.products.update((current) => (append ? [...current, ...items] : items));
      this.requirements.set([]);
    } else {
      const items = result.items as RequirementCard[];
      this.requirements.update((current) => (append ? [...current, ...items] : items));
      this.products.set([]);
    }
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
    }).pipe(
      map(({ categories, states, cities }) => {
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
        if (filters.priceMin !== null || filters.priceMax !== null) {
          chips.push({ key: 'price', label: priceChipLabel(this.copy().priceLabel, filters.priceMin, filters.priceMax) });
        }
        return chips;
      }),
    );
  }
}
