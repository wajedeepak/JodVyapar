import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { DateRange, TimePoint } from '../../core/admin/admin.models';
import { DataCell, DataColumn, DataTable, DataTableStatus } from './data-table/data-table';
import { DateRangePicker, lastDays, rangeDays, todayInIndia } from './date-range-picker/date-range-picker';
import { LineChart, shortDate } from './charts/line-chart';
import { StatCard } from './stat-card/stat-card';

describe('StatCard', () => {
  function render(inputs: Record<string, unknown>) {
    const fixture = TestBed.createComponent(StatCard);
    for (const [key, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(key, value);
    }
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows the label, value and change against the previous period', () => {
    const el = render({ label: 'Finalized deals', value: '12', current: 12, previous: 8 });
    expect(el.querySelector('.label')?.textContent).toBe('Finalized deals');
    expect(el.querySelector('.value')?.textContent).toBe('12');
    expect(el.querySelector('.change')?.textContent).toContain('+50% vs previous period');
    expect(el.querySelector('.change')?.classList).toContain('up');
  });

  it('shows a fall as down and no change as flat', () => {
    expect(render({ label: 'A', value: '5', current: 5, previous: 10 }).querySelector('.change.down')?.textContent).toContain('-50%');
    expect(render({ label: 'A', value: '0', current: 0, previous: 0 }).querySelector('.change')?.textContent).toContain('No change');
  });

  it('handles a previous value of zero without dividing by it', () => {
    expect(render({ label: 'A', value: '3', current: 3, previous: 0 }).querySelector('.change')?.textContent).toContain('(was 0)');
  });

  it('shows no change line without both numbers', () => {
    expect(render({ label: 'A', value: '3' }).querySelector('.change')).toBeNull();
  });
});

interface Row {
  id: string;
  name: string;
  count: number;
}

@Component({
  imports: [DataTable, DataCell],
  template: `
    <app-data-table caption="Things" [columns]="columns" [rows]="rows()" [status]="status()" error="Boom" [totalCount]="rows().length" (retry)="retried = retried + 1">
      <ng-template appCell="name" let-row><b class="custom">{{ row.name }}</b></ng-template>
    </app-data-table>
  `,
})
class TableHost {
  readonly columns: DataColumn<Row>[] = [
    { key: 'name', label: 'Name', sortValue: (r) => r.name },
    { key: 'count', label: 'Count', sortValue: (r) => r.count, align: 'end' },
  ];
  readonly rows = signal<Row[]>([
    { id: '1', name: 'Beta', count: 2 },
    { id: '2', name: 'Alpha', count: 9 },
  ]);
  readonly status = signal<DataTableStatus>('ready');
  retried = 0;
}

describe('DataTable', () => {
  function setup() {
    const fixture = TestBed.createComponent(TableHost);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const names = () => Array.from(el.querySelectorAll('tbody tr td:first-child')).map((td) => td.textContent?.trim());
    return { fixture, el, host: fixture.componentInstance, names };
  }

  it('renders rows as a table and as cards, using cell templates', () => {
    const { el, names } = setup();
    expect(names()).toEqual(['Beta', 'Alpha']);
    expect(el.querySelectorAll('.cards li').length).toBe(2);
    expect(el.querySelector('tbody .custom')?.textContent).toBe('Beta');
    expect(el.querySelector('tbody td:nth-child(2)')?.textContent?.trim()).toBe('2');
  });

  it('sorts the current page by a column, ascending then descending', () => {
    const { fixture, el, names } = setup();
    const sortButton = el.querySelector<HTMLButtonElement>('th button.sort')!;
    sortButton.click();
    fixture.detectChanges();
    expect(names()).toEqual(['Alpha', 'Beta']);
    expect(el.querySelector('th')?.getAttribute('aria-sort')).toBe('ascending');
    sortButton.click();
    fixture.detectChanges();
    expect(names()).toEqual(['Beta', 'Alpha']);
  });

  it('shows the empty state, the error with Retry, and the loading state', () => {
    const { fixture, el, host } = setup();
    host.rows.set([]);
    fixture.detectChanges();
    expect(el.querySelector('app-empty-state')).not.toBeNull();

    host.status.set('error');
    fixture.detectChanges();
    expect(el.textContent).toContain('Boom');
    el.querySelector<HTMLButtonElement>('app-alert-banner button')!.click();
    expect(host.retried).toBe(1);

    host.status.set('loading');
    fixture.detectChanges();
    expect(el.querySelector('[aria-busy="true"]')).not.toBeNull();
  });
});

describe('DateRangePicker', () => {
  const now = new Date('2026-11-21T20:00:00Z'); // 22 Nov, 01:30 in India

  it('works in whole India days', () => {
    expect(todayInIndia(now)).toBe('2026-11-22');
    expect(lastDays(7, now)).toEqual({ from: '2026-11-16', to: '2026-11-22' });
    expect(rangeDays({ from: '2026-11-16', to: '2026-11-22' })).toBe(7);
  });

  function setup(range: DateRange) {
    const fixture = TestBed.createComponent(DateRangePicker);
    fixture.componentRef.setInput('range', range);
    const emitted: DateRange[] = [];
    fixture.componentInstance.rangeChange.subscribe((r) => emitted.push(r));
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement, emitted };
  }

  function toggle(el: HTMLElement, label: string) {
    const button = Array.from(el.querySelectorAll<HTMLButtonElement>('mat-button-toggle button')).find((b) => b.textContent?.includes(label));
    button!.click();
  }

  it('emits the last 7 days from the preset', () => {
    const { el, emitted } = setup(lastDays(30));
    toggle(el, 'Last 7 days');
    expect(emitted).toEqual([lastDays(7)]);
  });

  it('validates a custom range before emitting it', () => {
    const { fixture, el, emitted } = setup(lastDays(30));
    toggle(el, 'Custom');
    fixture.detectChanges();

    const picker = fixture.componentInstance as unknown as { from: string; to: string };
    picker.from = '2026-11-10';
    picker.to = '2026-11-01';
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain("can't be after");
    expect(emitted).toEqual([]);

    picker.from = '2024-01-01';
    picker.to = '2026-01-01';
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('at most 366 days');

    picker.from = '2026-11-01';
    picker.to = '2026-11-10';
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    expect(emitted).toEqual([{ from: '2026-11-01', to: '2026-11-10' }]);
  });
});

describe('LineChart', () => {
  function render(points: TimePoint[]) {
    const fixture = TestBed.createComponent(LineChart);
    fixture.componentRef.setInput('title', 'Quote requests');
    fixture.componentRef.setInput('points', points);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('draws the line and describes it for screen readers', () => {
    const el = render([
      { start: '2026-11-01', count: 2 },
      { start: '2026-11-02', count: 5 },
      { start: '2026-11-03', count: 1 },
    ]);
    expect(el.querySelector('polyline')?.getAttribute('points')?.split(' ').length).toBe(3);
    expect(el.querySelector('.total')?.textContent).toContain('8');
    const label = el.querySelector('svg')?.getAttribute('aria-label') ?? '';
    expect(label).toContain('Quote requests: 8 in total');
    expect(label).toContain(`highest 5 on ${shortDate('2026-11-02')}`);
  });

  it('copes with no data', () => {
    const el = render([]);
    expect(el.querySelector('polyline')).toBeNull();
    expect(el.querySelector('svg')?.getAttribute('aria-label')).toBe('Quote requests: no data');
  });
});
