import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { Params, RouterLink } from '@angular/router';

/**
 * A category as a link tile: icon, name, an optional line above it (the industry of a subcategory) and the
 * product count. Used by "Explore by industry" and "Popular categories".
 */
@Component({
  selector: 'app-category-tile',
  imports: [RouterLink, MatIcon],
  template: `
    <a class="tile" [routerLink]="link()" [queryParams]="queryParams()">
      <span class="icon" aria-hidden="true"><mat-icon>{{ icon() }}</mat-icon></span>
      <span class="text">
        @if (overline()) {
          <span class="overline">{{ overline() }}</span>
        }
        <span class="name">{{ name() }}</span>
        <span class="count">{{ countLabel() }}</span>
      </span>
    </a>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .tile {
      display: flex;
      align-items: center;
      gap: var(--jv-space-3);
      height: 100%;
      padding: var(--jv-space-3) var(--jv-space-4);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);
      color: var(--jv-color-text);
      text-decoration: none;
      transition: var(--jv-transition-colors);

      &:hover {
        border-color: var(--jv-color-primary-border);
        background: var(--jv-color-primary-soft);
        text-decoration: none;
      }
    }
    .icon {
      display: grid;
      flex: none;
      place-items: center;
      width: var(--jv-control-height);
      height: var(--jv-control-height);
      border-radius: var(--jv-radius-md);
      background: var(--jv-color-primary-soft);
      color: var(--jv-color-primary);
    }
    .text {
      display: flex;
      flex-direction: column;
      min-width: 0;
    }
    .overline {
      color: var(--jv-color-text-subtle);
      font-size: var(--jv-font-size-xs);
    }
    .name {
      font-weight: var(--jv-font-weight-semibold);
      line-height: var(--jv-line-height-snug);
    }
    .count {
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CategoryTile {
  readonly name = input.required<string>();
  readonly icon = input.required<string>();
  readonly countLabel = input.required<string>();
  readonly overline = input<string | null>(null);
  readonly link = input.required<string>();
  readonly queryParams = input<Params | null>(null);
}
