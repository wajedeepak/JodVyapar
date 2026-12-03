import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import type { TimePoint } from '../../../core/admin/admin.models';

/** Drawing units of the SVG; it stretches to the card (lines keep their width with non-scaling-stroke). */
const WIDTH = 600;
const HEIGHT = 160;
const PAD = 6;

/** "3 Nov" for an ISO date (yyyy-MM-dd), formatted in UTC so the day doesn't shift. */
export function shortDate(iso: string): string {
  return new Date(`${iso}T00:00:00Z`).toLocaleDateString('en-IN', { day: 'numeric', month: 'short', timeZone: 'UTC' });
}

/**
 * A small line chart (no chart library): one series of counts over time, with its total. The SVG holds only the
 * shapes; the axis labels (peak, zero, first/middle/last date) are HTML, so text never stretches. Screen readers
 * get a one-line summary and a table of every point.
 */
@Component({
  selector: 'app-line-chart',
  template: `
    <div class="head">
      <h3 class="title">{{ title() }}</h3>
      <span class="total">{{ total() }} total</span>
    </div>
    <div class="plot">
      <div class="y" aria-hidden="true">
        <span>{{ max() }}</span>
        <span>0</span>
      </div>
      <svg [attr.viewBox]="viewBox" preserveAspectRatio="none" role="img" [attr.aria-label]="summary()" class="chart">
        <line class="grid" x1="0" [attr.x2]="width" [attr.y1]="pad" [attr.y2]="pad" />
        <line class="grid" x1="0" [attr.x2]="width" [attr.y1]="height - pad" [attr.y2]="height - pad" />
        @if (area(); as a) {
          <path class="area" [attr.d]="a" />
        }
        @if (line(); as l) {
          <polyline class="line" [attr.points]="l" />
        }
      </svg>
    </div>
    <div class="x" aria-hidden="true">
      @for (label of xLabels(); track $index) {
        <span>{{ label }}</span>
      }
    </div>
    <table class="jv-sr-only">
      <caption>{{ title() }}</caption>
      <thead><tr><th scope="col">From</th><th scope="col">Count</th></tr></thead>
      <tbody>
        @for (point of points(); track point.start) {
          <tr><td>{{ point.start }}</td><td>{{ point.count }}</td></tr>
        }
      </tbody>
    </table>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-2);
      min-width: 0;
      padding: var(--jv-space-4);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
    }
    .head {
      display: flex;
      align-items: baseline;
      justify-content: space-between;
      gap: var(--jv-space-2);
    }
    .title {
      font-size: var(--jv-font-size-md);
    }
    .total {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
      white-space: nowrap;
    }
    .plot {
      display: flex;
      gap: var(--jv-space-2);
    }
    .y {
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
      text-align: end;
    }
    .chart {
      flex: 1;
      min-width: 0;
      height: calc(var(--jv-space-16) * 2);
    }
    .grid {
      stroke: var(--jv-color-border);
      stroke-width: 1;
      vector-effect: non-scaling-stroke;
    }
    .line {
      fill: none;
      stroke: var(--jv-color-primary);
      stroke-width: 2;
      stroke-linejoin: round;
      vector-effect: non-scaling-stroke;
    }
    .area {
      fill: var(--jv-color-primary-soft);
    }
    .x {
      display: flex;
      justify-content: space-between;
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-xs);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LineChart {
  readonly title = input.required<string>();
  readonly points = input.required<TimePoint[]>();

  protected readonly viewBox = `0 0 ${WIDTH} ${HEIGHT}`;
  protected readonly width = WIDTH;
  protected readonly height = HEIGHT;
  protected readonly pad = PAD;

  protected readonly total = computed(() => this.points().reduce((sum, p) => sum + p.count, 0));
  protected readonly max = computed(() => Math.max(1, ...this.points().map((p) => p.count)));

  private readonly coords = computed(() => {
    const points = this.points();
    const max = this.max();
    const span = Math.max(1, points.length - 1);
    return points.map((p, i) => ({
      x: points.length === 1 ? WIDTH / 2 : (WIDTH * i) / span,
      y: PAD + (HEIGHT - 2 * PAD) * (1 - p.count / max),
    }));
  });

  protected readonly line = computed(() => this.coords().map((c) => `${c.x.toFixed(1)},${c.y.toFixed(1)}`).join(' ') || null);

  protected readonly area = computed(() => {
    const coords = this.coords();
    if (coords.length < 2) {
      return null;
    }
    const base = HEIGHT - PAD;
    return `M${coords[0].x},${base} ${coords.map((c) => `L${c.x.toFixed(1)},${c.y.toFixed(1)}`).join(' ')} L${coords[coords.length - 1].x},${base} Z`;
  });

  protected readonly xLabels = computed(() => {
    const points = this.points();
    if (points.length === 0) {
      return [];
    }
    const picks = points.length <= 2 ? [0, points.length - 1] : [0, Math.floor((points.length - 1) / 2), points.length - 1];
    return [...new Set(picks)].map((i) => shortDate(points[i].start));
  });

  protected readonly summary = computed(() => {
    const points = this.points();
    if (points.length === 0) {
      return `${this.title()}: no data`;
    }
    const peak = points.reduce((a, b) => (b.count > a.count ? b : a));
    return `${this.title()}: ${this.total()} in total from ${shortDate(points[0].start)} to ${shortDate(points[points.length - 1].start)}, highest ${peak.count} on ${shortDate(peak.start)}.`;
  });
}
