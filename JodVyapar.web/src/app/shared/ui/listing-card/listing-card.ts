import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';

import type { ListingFact } from '../../../core/listings/listing-format';

/**
 * One product or requirement in a list. Put a status badge in `[listingBadge]`, extra content (owner
 * line, match reasons) in `[listingExtra]` and buttons in `[listingActions]`. `showImage` reserves the
 * picture area, with a placeholder when there is no image. With `link`, the title becomes a link that
 * covers the whole card (links and buttons inside the slots stay clickable) and `opened` fires on click.
 */
@Component({
  selector: 'app-listing-card',
  imports: [MatIcon, NgTemplateOutlet, RouterLink],
  template: `
    @if (showImage()) {
      <div class="media">
        @if (imageUrl(); as url) {
          <img [src]="url" alt="" loading="lazy" />
        } @else {
          <mat-icon aria-hidden="true">image</mat-icon>
        }
      </div>
    }
    <div class="body">
      <div class="heading">
        @if (headingLevel() === 3) {
          <h3 class="title"><ng-container *ngTemplateOutlet="titleText" /></h3>
        } @else {
          <h2 class="title"><ng-container *ngTemplateOutlet="titleText" /></h2>
        }
        <ng-template #titleText>
          @if (link(); as target) {
            <a class="title-link" [routerLink]="target" (click)="opened.emit()">{{ title() }}</a>
          } @else {
            {{ title() }}
          }
        </ng-template>
        <ng-content select="[listingBadge]" />
      </div>
      <p class="category">{{ category() }}</p>
      @if (description(); as text) {
        <p class="description">{{ text }}</p>
      }
      <ul class="facts">
        @for (fact of facts(); track fact.text) {
          <li>
            <mat-icon aria-hidden="true">{{ fact.icon }}</mat-icon>
            <span>{{ fact.text }}</span>
          </li>
        }
      </ul>
      <ng-content select="[listingExtra]" />
      <div class="actions"><ng-content select="[listingActions]" /></div>
    </div>
  `,
  styleUrl: './listing-card.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.is-link]': 'link() !== null' },
})
export class ListingCard {
  readonly title = input.required<string>();
  /** For example "Textiles › Fabrics". */
  readonly category = input.required<string>();
  readonly facts = input.required<ListingFact[]>();
  readonly description = input<string | null>(null);
  readonly showImage = input(false);
  readonly imageUrl = input<string | null>(null);
  readonly headingLevel = input<2 | 3>(2);
  /** Router link for the whole card (a results card). */
  readonly link = input<string | readonly unknown[] | null>(null);
  /** Fires when the card's link is followed. */
  readonly opened = output<void>();
}
