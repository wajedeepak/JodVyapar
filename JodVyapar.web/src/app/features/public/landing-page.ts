import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Router, RouterLink } from '@angular/router';
import { catchError, of } from 'rxjs';

import { Category, ReferenceDataService } from '../../core/reference/reference-data.service';
import { SEARCH_QUERY_MAX_LENGTH } from '../../core/search/search.models';
import { DiscoverySections } from './discovery-sections';

export interface LandingStep {
  icon: string;
  title: string;
  text: string;
}

export const HOW_IT_WORKS: readonly LandingStep[] = [
  { icon: 'search', title: 'Search', text: 'Find products by name, category, location and price, from businesses across India.' },
  { icon: 'request_quote', title: 'Request a quote', text: 'Tell the seller the quantity, your target price and the quality you need.' },
  { icon: 'handshake', title: 'Negotiate and finalize', text: 'Counter on quantity, price and quality until you both accept.' },
];

export const TRUST_POINTS: readonly LandingStep[] = [
  {
    icon: 'lock',
    title: 'Identity protected',
    text: 'Buyers and sellers stay anonymous until the deal is agreed. No calls or spam before that.',
  },
  {
    icon: 'verified',
    title: 'Verified businesses',
    text: 'Every seller has a verified email. Look for "Documents verified" and "GST provided" on listings.',
  },
  { icon: 'savings', title: 'No commission in the pilot', text: 'Buying and selling on JodVyapar is free while we run the pilot.' },
];

/**
 * The text typed in the hero, as browse query params: a category or subcategory whose name matches exactly opens
 * that category; anything else is a text search. Empty opens the browse page as it is.
 */
export function heroSearchParams(text: string, categories: readonly Category[]): Record<string, string> {
  const q = text.trim();
  if (!q) {
    return {};
  }
  const wanted = q.toLocaleLowerCase('en-IN');
  const category = [...categories, ...categories.flatMap((c) => c.children)].find((c) => c.name.toLocaleLowerCase('en-IN') === wanted);
  return category ? { categoryId: category.id } : { q };
}

/**
 * "/" for signed-out visitors (signed-in users get Home or /admin): hero with search and the two ways in, the
 * discovery sections, how it works, trust points and a final call to action. The layout (top bar and footer) is
 * PublicShell.
 */
@Component({
  selector: 'app-landing-page',
  imports: [ReactiveFormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatIcon, MatInputModule, DiscoverySections],
  templateUrl: './landing-page.html',
  styleUrl: './landing-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPage {
  private readonly router = inject(Router);
  private readonly referenceData = inject(ReferenceDataService);

  protected readonly maxLength = SEARCH_QUERY_MAX_LENGTH;
  protected readonly steps = HOW_IT_WORKS;
  protected readonly trustPoints = TRUST_POINTS;
  protected readonly text = new FormControl('', { nonNullable: true });

  /** For matching a typed category name; the search still works (as text) if this fails. */
  private readonly categories = toSignal(this.referenceData.getCategories().pipe(catchError(() => of<Category[]>([]))), {
    initialValue: [] as Category[],
  });

  protected search(event: Event): void {
    event.preventDefault();
    this.router.navigate(['/browse'], { queryParams: heroSearchParams(this.text.value, this.categories()) });
  }
}
