import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';

import { formatDate, requirementFacts } from '../../core/listings/listing-format';
import { RequirementDetail } from '../../core/search/search.models';
import { SearchService } from '../../core/search/search.service';
import { AlertBanner, Badge, EmptyState, OwnerCard, Skeleton } from '../../shared/ui';
import { ListingDetailBase } from './listing-detail-base';

/** /requirements/:id: a public buyer requirement (read-only, no contact details), opened from search results. */
@Component({
  selector: 'app-requirement-detail-page',
  imports: [RouterLink, MatButtonModule, MatIcon, AlertBanner, Badge, EmptyState, OwnerCard, Skeleton],
  template: `
    @switch (status()) {
      @case ('loading') {
        <div class="detail" aria-busy="true">
          <span class="jv-sr-only" role="status">Loading requirement…</span>
          <div class="main"><app-skeleton shape="title" width="70%" /><app-skeleton width="50%" /><app-skeleton shape="block" /></div>
          <app-skeleton shape="block" />
        </div>
      }

      @case ('not-found') {
        <section class="card">
          <app-empty-state
            icon="assignment"
            title="Requirement not found"
            message="This requirement doesn't exist, has expired or is no longer open."
            [headingLevel]="1"
          >
            <div emptyStateActions>
              <a mat-flat-button routerLink="/search">Back to search</a>
            </div>
          </app-empty-state>
        </section>
      }

      @case ('error') {
        <h1 class="jv-sr-only">Requirement</h1>
        <app-alert-banner type="error" title="Couldn't load this requirement">
          <p>{{ loadError() }}</p>
          <button mat-button type="button" class="banner-action" (click)="reload()">Retry</button>
        </app-alert-banner>
      }

      @case ('ready') {
        @if (detail(); as d) {
          <a class="back" routerLink="/search"><mat-icon aria-hidden="true">arrow_back</mat-icon>Back to search</a>

          @if (isOwn(d.buyer.userId)) {
            <app-alert-banner type="info">
              <p>This is your requirement, as sellers see it.</p>
              <a mat-button class="banner-action" [routerLink]="['/requirements', d.requirement.id, 'edit']">Edit requirement</a>
            </app-alert-banner>
          }

          <div class="detail">
            <article class="main">
              <div class="heading">
                <p class="category">{{ d.requirement.parentCategoryName }} › {{ d.requirement.categoryName }}</p>
                <h1>{{ d.requirement.title }}</h1>
              </div>

              <ul class="facts">
                @for (fact of facts(); track fact.text) {
                  <li><mat-icon aria-hidden="true">{{ fact.icon }}</mat-icon>{{ fact.text }}</li>
                }
                @if (d.requirement.budgetMin === null && d.requirement.budgetMax === null) {
                  <li><mat-icon aria-hidden="true">payments</mat-icon>Budget not specified</li>
                }
                <li><mat-icon aria-hidden="true">event</mat-icon>Posted on {{ postedOn() }}</li>
                <li><mat-icon aria-hidden="true">schedule</mat-icon>Open until {{ openUntil() }}</li>
              </ul>

              @if (d.requirement.description) {
                <section class="section">
                  <h2>Details</h2>
                  <p class="description">{{ d.requirement.description }}</p>
                </section>
              }

              @if (d.requirement.keywords.length) {
                <section class="section">
                  <h2>Keywords</h2>
                  <div class="keywords">
                    @for (keyword of d.requirement.keywords; track keyword) {
                      <app-badge>{{ keyword }}</app-badge>
                    }
                  </div>
                </section>
              }
            </article>

            <app-owner-card class="owner" heading="About the buyer" [owner]="d.buyer" [isOwn]="isOwn(d.buyer.userId)" />
          </div>
        }
      }
    }
  `,
  styleUrl: './listing-detail.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RequirementDetailPage extends ListingDetailBase<RequirementDetail> {
  private readonly search = inject(SearchService);

  protected readonly facts = computed(() => {
    const detail = this.detail();
    return detail ? requirementFacts(detail.requirement) : [];
  });
  protected readonly postedOn = computed(() => {
    const detail = this.detail();
    return detail ? formatDate(detail.requirement.createdAt) : '';
  });
  protected readonly openUntil = computed(() => {
    const detail = this.detail();
    return detail ? formatDate(detail.requirement.expiresAt) : '';
  });

  protected fetch(id: string): Observable<RequirementDetail> {
    return this.search.getRequirement(id);
  }

  protected pageTitle(detail: RequirementDetail): string {
    return detail.requirement.title;
  }
}
