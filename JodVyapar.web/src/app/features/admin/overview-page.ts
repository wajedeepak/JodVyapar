import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subject, catchError, forkJoin, map, merge, of, switchMap, tap } from 'rxjs';

import { DateRange, DealMetrics, Funnel, Overview, TimeSeries, TimeSeriesMetric, TopItem, TopLists } from '../../core/admin/admin.models';
import { AdminService } from '../../core/admin/admin.service';
import { formatMoney } from '../../core/deals/deal-format';
import { errorMessage } from '../../core/forms/form-errors';
import { AlertBanner, DateRangePicker, FunnelChart, LineChart, PageHeader, Skeleton, StatCard, lastDays, shortDate } from '../../shared/ui';

interface Data {
  overview: Overview;
  funnel: Funnel;
  deals: DealMetrics;
  top: TopLists;
  series: TimeSeries[];
}

const SERIES: readonly { metric: TimeSeriesMetric; title: string }[] = [
  { metric: 'finalizedDeals', title: 'Finalized deals' },
  { metric: 'quoteRequests', title: 'Quote requests' },
  { metric: 'searches', title: 'Searches' },
  { metric: 'registrations', title: 'Registrations' },
];

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;

const number = new Intl.NumberFormat('en-IN');

function percent(rate: number | null): string {
  return rate === null ? '–' : `${Math.round(rate * 1000) / 10}%`;
}

function hours(value: number | null): string {
  if (value === null) {
    return '–';
  }
  return value >= 48 ? `${Math.round((value / 24) * 10) / 10} days` : `${Math.round(value * 10) / 10} h`;
}

/**
 * /admin/overview: the headline (finalized deals and the finalization rate), period figures with the change versus
 * the previous period, current totals, the funnel, four trend charts and the top lists. The range is in the URL
 * (?from=&to=, whole days in India time); day buckets up to 62 days, weeks beyond.
 */
@Component({
  selector: 'app-admin-overview-page',
  imports: [MatButtonModule, MatIcon, RouterLink, AlertBanner, DateRangePicker, FunnelChart, LineChart, PageHeader, Skeleton, StatCard],
  templateUrl: './overview-page.html',
  styleUrls: ['./admin-pages.scss', './overview-page.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OverviewPage {
  private readonly admin = inject(AdminService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly range = toSignal(
    this.route.queryParamMap.pipe(
      map((params): DateRange => {
        const from = params.get('from') ?? '';
        const to = params.get('to') ?? '';
        return ISO_DATE.test(from) && ISO_DATE.test(to) && from <= to ? { from, to } : lastDays(30);
      }),
    ),
    { requireSync: true },
  );
  protected readonly days = computed(() => Math.round((Date.parse(this.range().to) - Date.parse(this.range().from)) / 86_400_000) + 1);
  protected readonly previousLabel = computed(() => `vs previous ${this.days()} days`);

  protected readonly status = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly data = signal<Data | null>(null);

  protected readonly seriesTitles = SERIES;
  protected readonly number = (n: number) => number.format(n);
  protected readonly percent = percent;
  protected readonly hours = hours;
  protected readonly money = formatMoney;
  protected readonly shortDate = shortDate;

  protected readonly topLists = computed(() => {
    const top = this.data()?.top;
    if (!top) {
      return [];
    }
    return [
      { title: 'Most searched categories', items: top.searchedCategories, empty: 'No searches used a category filter.' },
      { title: 'Most quoted categories', items: top.quotedCategories, empty: 'No quote requests.' },
      { title: 'Top cities for searches', items: top.searchCities, empty: 'No searches.' },
      { title: 'Top states for searches', items: top.searchStates, empty: 'No searches.' },
      { title: 'Top cities for finalized deals', items: top.dealCities, empty: 'No finalized deals.' },
      { title: 'Top states for finalized deals', items: top.dealStates, empty: 'No finalized deals.' },
      { title: 'Products with the most quote requests', items: top.products, empty: 'No quote requests.' },
    ] satisfies { title: string; items: TopItem[]; empty: string }[];
  });

  private readonly retry = new Subject<void>();

  constructor() {
    merge(toObservable(this.range), this.retry.pipe(map(() => this.range())))
      .pipe(
        tap(() => {
          this.status.set('loading');
          this.loadError.set(null);
        }),
        switchMap((range) => {
          const interval = this.days() > 62 ? 'week' : 'day';
          return forkJoin({
            overview: this.admin.overview(range),
            funnel: this.admin.funnel(range),
            deals: this.admin.dealMetrics(range),
            top: this.admin.top(range),
            series: forkJoin(SERIES.map((s) => this.admin.timeSeries(s.metric, interval, range))),
          }).pipe(
            map((data) => ({ data })),
            catchError((err: unknown) => of({ error: errorMessage(err) })),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => {
        if ('error' in outcome) {
          this.loadError.set(outcome.error);
          this.status.set('error');
        } else {
          this.data.set(outcome.data);
          this.status.set('ready');
        }
      });
  }

  protected setRange(range: DateRange): void {
    this.router.navigate([], { relativeTo: this.route, queryParams: { from: range.from, to: range.to } });
  }

  protected reload(): void {
    this.retry.next();
  }
}
