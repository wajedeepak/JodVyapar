import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, Directive, TemplateRef, computed, contentChildren, inject, input, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';

import { AlertBanner } from '../alert-banner/alert-banner';
import { EmptyState } from '../empty-state/empty-state';
import { Pager } from '../pager/pager';
import { Skeleton } from '../skeleton/skeleton';

export interface DataColumn<T> {
  key: string;
  label: string;
  /** Sorts the rows on screen (the current page) by this value. */
  sortValue?: (row: T) => string | number | null;
  align?: 'start' | 'end';
  /** Left out of the mobile card (e.g. a column already used as the card title). */
  hideOnCard?: boolean;
}

/** The template for one column's cells: `<ng-template appCell="name" let-row>…</ng-template>`. Defaults to row[key]. */
@Directive({ selector: 'ng-template[appCell]' })
export class DataCell {
  readonly key = input.required<string>({ alias: 'appCell' });
  readonly template = inject<TemplateRef<{ $implicit: unknown }>>(TemplateRef);
}

export type DataTableStatus = 'loading' | 'ready' | 'error';

/**
 * A table with the standard states (skeleton, error with Retry, empty), a pager, and sorting of the rows on
 * screen by any column with `sortValue`. Below `md` each row becomes a card of label/value pairs, so it works
 * from 360px. Cell content comes from `appCell` templates; text is always rendered as text, never HTML.
 */
@Component({
  selector: 'app-data-table',
  imports: [NgTemplateOutlet, MatButtonModule, MatIcon, AlertBanner, EmptyState, Pager, Skeleton],
  template: `
    @switch (status()) {
      @case ('loading') {
        <div aria-busy="true">
          <span class="jv-sr-only" role="status">Loading…</span>
          <app-skeleton shape="block" />
          <app-skeleton shape="block" />
        </div>
      }
      @case ('error') {
        <app-alert-banner type="error" [title]="errorTitle()">
          <p>{{ error() }}</p>
          <button mat-button type="button" class="jv-banner-action" (click)="retry.emit()">Retry</button>
        </app-alert-banner>
      }
      @default {
        @if (sortedRows().length === 0) {
          <app-empty-state class="empty" [icon]="emptyIcon()" [title]="emptyTitle()" [message]="emptyMessage() ?? undefined" [compact]="true" />
        } @else {
          <table class="table" [attr.aria-label]="caption()">
            <thead>
              <tr>
                @for (column of columns(); track column.key) {
                  <th scope="col" [class.end]="column.align === 'end'" [attr.aria-sort]="ariaSort(column.key)">
                    @if (column.sortValue) {
                      <button type="button" class="sort" (click)="toggleSort(column.key)">
                        {{ column.label }}
                        <mat-icon aria-hidden="true">{{ sortIcon(column.key) }}</mat-icon>
                      </button>
                    } @else {
                      {{ column.label }}
                    }
                  </th>
                }
              </tr>
            </thead>
            <tbody>
              @for (row of sortedRows(); track rowKey(row)) {
                <tr>
                  @for (column of columns(); track column.key) {
                    <td [class.end]="column.align === 'end'">
                      <ng-container *ngTemplateOutlet="cellFor(column.key) ?? plain; context: { $implicit: row, key: column.key }" />
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>

          <ul class="cards" [attr.aria-label]="caption()">
            @for (row of sortedRows(); track rowKey(row)) {
              <li class="card">
                <dl>
                  @for (column of cardColumns(); track column.key) {
                    <div class="pair">
                      <dt>{{ column.label }}</dt>
                      <dd><ng-container *ngTemplateOutlet="cellFor(column.key) ?? plain; context: { $implicit: row, key: column.key }" /></dd>
                    </div>
                  }
                </dl>
              </li>
            }
          </ul>
        }
        <app-pager [page]="page()" [pageSize]="pageSize()" [totalCount]="totalCount()" (pageChange)="pageChange.emit($event)" />
      }
    }

    <ng-template #plain let-row let-key="key">{{ valueOf(row, key) }}</ng-template>
  `,
  styles: `
    @use 'breakpoints' as bp;

    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
    }
    .table {
      display: none;
      width: 100%;
      border-collapse: collapse;
      overflow: hidden;
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
      font-size: var(--jv-font-size-sm);

      @include bp.up(md) {
        display: table;
      }
    }
    th,
    td {
      padding: var(--jv-space-3) var(--jv-space-4);
      text-align: start;
      vertical-align: top;
      overflow-wrap: anywhere;
    }
    th {
      background: var(--jv-color-surface-muted);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      font-weight: var(--jv-font-weight-semibold);
      white-space: nowrap;
    }
    td {
      border-top: var(--jv-border-width) solid var(--jv-color-border);
    }
    .end {
      text-align: end;
    }
    .sort {
      display: inline-flex;
      align-items: center;
      gap: var(--jv-space-1);
      padding: 0;
      border: 0;
      background: none;
      color: inherit;
      font: inherit;
      cursor: pointer;

      mat-icon {
        width: var(--jv-font-size-sm);
        height: var(--jv-font-size-sm);
        font-size: var(--jv-font-size-sm);
      }
    }
    .cards {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      margin: 0;
      padding: 0;
      list-style: none;

      @include bp.up(md) {
        display: none;
      }
    }
    .card {
      padding: var(--jv-space-4);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
    dl {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-2);
      margin: 0;
    }
    .pair {
      display: grid;
      grid-template-columns: minmax(0, 2fr) minmax(0, 3fr);
      gap: var(--jv-space-2);
      font-size: var(--jv-font-size-sm);
    }
    dt {
      color: var(--jv-color-text-muted);
    }
    dd {
      margin: 0;
      overflow-wrap: anywhere;
    }
    .empty {
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DataTable<T> {
  readonly columns = input.required<DataColumn<T>[]>();
  readonly rows = input.required<T[]>();
  readonly status = input.required<DataTableStatus>();
  readonly caption = input.required<string>();
  readonly error = input<string | null>(null);
  readonly errorTitle = input("Couldn't load this list");
  readonly emptyIcon = input('inbox');
  readonly emptyTitle = input('Nothing here');
  readonly emptyMessage = input<string | null>('Try other filters.');
  readonly page = input(1);
  readonly pageSize = input(20);
  readonly totalCount = input(0);
  /** Field used to track rows (default "id"). */
  readonly idKey = input('id');

  readonly retry = output<void>();
  readonly pageChange = output<number>();

  private readonly cells = contentChildren(DataCell);
  protected readonly sort = signal<{ key: string; desc: boolean } | null>(null);

  protected readonly cardColumns = computed(() => this.columns().filter((c) => !c.hideOnCard));

  protected readonly sortedRows = computed(() => {
    const sort = this.sort();
    const column = sort ? this.columns().find((c) => c.key === sort.key) : undefined;
    if (!sort || !column?.sortValue) {
      return this.rows();
    }
    const value = column.sortValue;
    return [...this.rows()].sort((a, b) => {
      const x = value(a);
      const y = value(b);
      const order = x === y ? 0 : x === null ? 1 : y === null ? -1 : x < y ? -1 : 1;
      return sort.desc ? -order : order;
    });
  });

  protected cellFor(key: string): TemplateRef<unknown> | null {
    return this.cells().find((c) => c.key() === key)?.template ?? null;
  }

  protected valueOf(row: T, key: string): unknown {
    return (row as Record<string, unknown>)[key];
  }

  protected rowKey(row: T): unknown {
    return (row as Record<string, unknown>)[this.idKey()];
  }

  protected toggleSort(key: string): void {
    const current = this.sort();
    this.sort.set(current?.key === key ? (current.desc ? null : { key, desc: true }) : { key, desc: false });
  }

  protected sortIcon(key: string): string {
    const current = this.sort();
    return current?.key !== key ? 'unfold_more' : current.desc ? 'arrow_downward' : 'arrow_upward';
  }

  protected ariaSort(key: string): string | null {
    const current = this.sort();
    return current?.key === key ? (current.desc ? 'descending' : 'ascending') : null;
  }
}
