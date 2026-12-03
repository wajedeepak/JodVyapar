import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Params, RouterLink } from '@angular/router';

import type { LoadStatus } from '../../../core/public/loadable';
import { AlertBanner } from '../alert-banner/alert-banner';
import { Skeleton } from '../skeleton/skeleton';

/**
 * A landing / Home section around a list of tiles: heading, optional subtitle and "See all" link, skeleton tiles
 * while loading, a compact error with Retry, and nothing at all once loaded with no items (the section hides itself).
 * Put `<li>` items inside. `layout="rail"` scrolls sideways on phones and becomes a grid from 960px;
 * `layout="grid"` is always a grid (category tiles, 2 columns at 360px).
 */
@Component({
  selector: 'app-discovery-section',
  imports: [RouterLink, MatButtonModule, MatIcon, AlertBanner, Skeleton],
  template: `
    @if (status() !== 'ready' || !empty()) {
      <section class="section" [attr.aria-labelledby]="headingId()">
        <div class="head">
          <div class="titles">
            <h2 [id]="headingId()">{{ heading() }}</h2>
            @if (subtitle()) {
              <p class="subtitle">{{ subtitle() }}</p>
            }
          </div>
          @if (seeAllLink() && status() === 'ready') {
            <a mat-button class="see-all" [routerLink]="seeAllLink()" [queryParams]="seeAllParams()">
              See all<span class="jv-sr-only"> {{ heading() }}</span>
              <mat-icon iconPositionEnd aria-hidden="true">arrow_forward</mat-icon>
            </a>
          }
        </div>
        @switch (status()) {
          @case ('loading') {
            <span class="jv-sr-only" role="status">Loading {{ heading() }}…</span>
            <ul class="list" [class]="layout()" aria-busy="true">
              @for (i of placeholders(); track i) {
                <li class="placeholder" [class.small]="layout() === 'grid'" aria-hidden="true">
                  <app-skeleton shape="block" />
                  @if (layout() === 'rail') {
                    <app-skeleton width="80%" />
                    <app-skeleton width="50%" />
                  }
                </li>
              }
            </ul>
          }
          @case ('error') {
            <app-alert-banner type="error" [title]="errorTitle()">
              <p>{{ error() }}</p>
              <button mat-button type="button" class="jv-banner-action" (click)="retry.emit()">Retry</button>
            </app-alert-banner>
          }
          @default {
            <ul class="list" [class]="layout()">
              <ng-content />
            </ul>
          }
        }
      </section>
    }
  `,
  styles: `
    @use 'breakpoints' as bp;

    :host {
      display: block;
    }
    .section {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
    }
    .head {
      display: flex;
      align-items: flex-end;
      justify-content: space-between;
      gap: var(--jv-space-3);
    }
    h2 {
      margin: 0;
    }
    .subtitle {
      margin: var(--jv-space-1) 0 0;
      color: var(--jv-color-text-muted);
    }
    .see-all {
      flex: none;
    }
    .list {
      display: grid;
      gap: var(--jv-space-4);
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .rail {
      // Phones: one sideways-scrolling row; from md: a grid.
      grid-auto-columns: var(--jv-tile-width);
      grid-auto-flow: column;
      overflow-x: auto;
      margin: 0 calc(-1 * var(--jv-space-4));
      padding: 0 var(--jv-space-4) var(--jv-space-2);
      overscroll-behavior-x: contain;

      @include bp.up(md) {
        grid-template-columns: repeat(auto-fill, minmax(var(--jv-tile-width), 1fr));
        grid-auto-flow: row;
        overflow-x: visible;
        margin: 0;
        padding: 0;
      }
    }
    .grid {
      grid-template-columns: repeat(auto-fill, minmax(var(--jv-tile-width-sm), 1fr));
      gap: var(--jv-space-3);

      @include bp.up(sm) {
        grid-template-columns: repeat(auto-fill, minmax(var(--jv-tile-width), 1fr));
      }
    }
    .placeholder {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-2);

      app-skeleton:first-child {
        aspect-ratio: 4 / 3;
        height: auto;
      }
      &.small app-skeleton:first-child {
        aspect-ratio: auto;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DiscoverySection {
  readonly heading = input.required<string>();
  /** Unique on the page; labels the section. */
  readonly headingId = input.required<string>();
  readonly subtitle = input<string | null>(null);
  readonly status = input.required<LoadStatus>();
  /** True when loaded with no items: the section renders nothing. */
  readonly empty = input.required<boolean>();
  readonly error = input<string | null>(null);
  readonly layout = input<'rail' | 'grid'>('rail');
  readonly seeAllLink = input<string | null>(null);
  readonly seeAllParams = input<Params | null>(null);
  readonly placeholderCount = input(4);

  readonly retry = output<void>();

  protected errorTitle(): string {
    return `Couldn't load ${this.heading().toLowerCase()}`;
  }

  protected placeholders(): number[] {
    return Array.from({ length: this.placeholderCount() }, (_, i) => i);
  }
}
