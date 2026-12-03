import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnDestroy, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import { Observable, filter } from 'rxjs';

import { AdminVerificationDetail } from '../../core/admin/admin.models';
import { AdminService } from '../../core/admin/admin.service';
import { fileNameFrom, formatFileSize, saveBlob } from '../../core/files/download';
import { errorMessage } from '../../core/forms/form-errors';
import type { VerificationDocument } from '../../core/profile/profile.models';
import { AlertBanner, EmptyState, PrimaryButton, Skeleton, VerificationStatusChip, askReason, confirm } from '../../shared/ui';
import { ListingDetailBase } from '../search/listing-detail-base';
import { AdminActionRunner } from './admin-actions';
import { businessTypeLabel } from './verifications-page';

interface Viewer {
  document: VerificationDocument;
  status: 'loading' | 'ready' | 'error';
  /** Object URL of the fetched file (released when the viewer changes or the page closes). */
  objectUrl?: string;
  safeUrl?: SafeResourceUrl;
  blob?: Blob;
  fileName?: string;
  error?: string;
}

/**
 * /admin/verifications/:userId: the user's details and documents, an inline viewer (image or PDF, fetched with the
 * admin's token, never a public URL), and Approve / Reject (reason required). Both decisions cover every pending
 * document, are audit-logged and email the user.
 */
@Component({
  selector: 'app-admin-verification-page',
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatIcon,
    MatProgressSpinnerModule,
    AlertBanner,
    EmptyState,
    PrimaryButton,
    Skeleton,
    VerificationStatusChip,
  ],
  template: `
    <div class="page">
      <a class="back" routerLink="/admin/verifications"><mat-icon aria-hidden="true">arrow_back</mat-icon>Verifications</a>
      @switch (status()) {
        @case ('loading') {
          <div aria-busy="true"><span class="jv-sr-only" role="status">Loading…</span><app-skeleton shape="block" /><app-skeleton shape="block" /></div>
        }
        @case ('not-found') {
          <app-empty-state icon="person_off" title="Not found" message="This user doesn't exist or has no company details." [headingLevel]="1" />
        }
        @case ('error') {
          <h1 class="jv-sr-only">Verification</h1>
          <app-alert-banner type="error" title="Couldn't load this verification">
            <p>{{ loadError() }}</p>
            <button mat-button type="button" class="jv-banner-action" (click)="reload()">Retry</button>
          </app-alert-banner>
        }
        @case ('ready') {
          @if (detail(); as v) {
            <header class="panel">
              <div class="toolbar">
                <div>
                  <h1>{{ v.companyName }}</h1>
                  <p class="muted">{{ v.fullName }} · <a [routerLink]="['/admin/users', v.userId]">View user</a></p>
                </div>
                <app-verification-status-chip [status]="v.status" />
              </div>
              @if (v.status === 'Pending') {
                <div class="actions">
                  <app-primary-button label="Approve" loadingLabel="Approving…" [loading]="busy() === 'approve'" [disabled]="busy() !== null" (click)="approve(v)" />
                  <button mat-stroked-button type="button" class="danger" [disabled]="busy() !== null" (click)="reject(v)">
                    <mat-icon aria-hidden="true">block</mat-icon>Reject
                  </button>
                </div>
                <p class="muted small">Approve or reject covers all {{ pendingCount() }} pending document(s). The user is emailed (without the document or your reason).</p>
              } @else if (v.status === 'Rejected' && v.rejectionReason) {
                <app-alert-banner type="warning" title="Rejected"><p>{{ v.rejectionReason }}</p></app-alert-banner>
              }
            </header>

            <div class="grid-2">
              <section class="panel" aria-labelledby="details-heading">
                <h2 id="details-heading">Details</h2>
                <dl class="details">
                  <dt>Type</dt><dd>{{ typeLabel(v.businessType) }}</dd>
                  <dt>Email</dt><dd><a [href]="'mailto:' + v.email">{{ v.email }}</a>{{ v.isEmailVerified ? ' (verified)' : '' }}</dd>
                  <dt>Mobile</dt><dd>+91 {{ v.mobile }}</dd>
                  <dt>GSTIN</dt><dd>{{ v.gstin ?? 'Not provided' }}</dd>
                  <dt>Location</dt><dd>{{ v.cityName }}, {{ v.stateName }}</dd>
                  <dt>Member since</dt><dd>{{ v.memberSince | date: 'd MMM y' }}</dd>
                </dl>
              </section>

              <section class="panel" aria-labelledby="documents-heading">
                <h2 id="documents-heading">Documents</h2>
                @if (v.documents.length) {
                  <ul class="list">
                    @for (doc of v.documents; track doc.id) {
                      <li [class.selected]="viewer()?.document?.id === doc.id">
                        <div>
                          <button mat-button type="button" class="jv-compact-action" (click)="view(v, doc)">
                            <mat-icon aria-hidden="true">{{ doc.contentType === 'application/pdf' ? 'picture_as_pdf' : 'image' }}</mat-icon>
                            {{ doc.documentTypeLabel }}
                          </button>
                          <div class="muted small">{{ doc.originalFileName }} · {{ size(doc.sizeBytes) }} · {{ doc.createdAt | date: 'd MMM y' }}</div>
                          @if (doc.rejectionReason) {
                            <div class="muted small">Reason: {{ doc.rejectionReason }}</div>
                          }
                        </div>
                        <app-verification-status-chip [status]="doc.status" />
                      </li>
                    }
                  </ul>
                } @else {
                  <p class="muted">No documents. The user removed them.</p>
                }
              </section>
            </div>

            <section class="panel" aria-labelledby="viewer-heading">
              <div class="toolbar">
                <h2 id="viewer-heading">{{ viewer() ? viewer()!.document.documentTypeLabel : 'Document viewer' }}</h2>
                @if (viewer()?.status === 'ready') {
                  <button mat-stroked-button type="button" (click)="downloadCurrent()">
                    <mat-icon aria-hidden="true">download</mat-icon>Download
                  </button>
                }
              </div>
              @switch (viewer()?.status) {
                @case ('loading') {
                  <p class="viewer-state" role="status"><mat-spinner diameter="20" strokeWidth="2" aria-hidden="true" />Loading the document…</p>
                }
                @case ('error') {
                  <app-alert-banner type="error" title="Couldn't open this document">
                    <p>{{ viewer()?.error }}</p>
                    <button mat-button type="button" class="jv-banner-action" (click)="view(v, viewer()!.document)">Retry</button>
                  </app-alert-banner>
                }
                @case ('ready') {
                  @if (viewer()!.document.contentType === 'application/pdf') {
                    <iframe class="viewer pdf" [src]="viewer()!.safeUrl" [title]="viewer()!.document.originalFileName"></iframe>
                  } @else {
                    <img class="viewer image" [src]="viewer()!.safeUrl" [alt]="viewer()!.document.documentTypeLabel + ', ' + viewer()!.document.originalFileName" />
                  }
                }
                @default {
                  <p class="muted">Choose a document above to view it here.</p>
                }
              }
            </section>
          }
        }
      }
    </div>
  `,
  styleUrl: './admin-pages.scss',
  styles: `
    .list li.selected {
      background: var(--jv-color-primary-soft);
    }
    .viewer-state {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);
      color: var(--jv-color-text-muted);
    }
    .viewer {
      width: 100%;
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-md);
      background: var(--jv-color-surface-muted);
    }
    .pdf {
      height: 75vh;
    }
    .image {
      max-height: 75vh;
      object-fit: contain;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminVerificationPage extends ListingDetailBase<AdminVerificationDetail> implements OnDestroy {
  private readonly admin = inject(AdminService);
  private readonly dialog = inject(MatDialog);
  private readonly actions = inject(AdminActionRunner);
  private readonly sanitizer = inject(DomSanitizer);

  protected readonly busy = signal<'approve' | 'reject' | null>(null);
  protected readonly viewer = signal<Viewer | null>(null);
  protected readonly pendingCount = computed(() => (this.detail()?.documents ?? []).filter((d) => d.status === 'Pending').length);

  protected fetch(id: string): Observable<AdminVerificationDetail> {
    return this.admin.verification(id);
  }

  protected pageTitle(detail: AdminVerificationDetail): string {
    return `${detail.companyName} | Verification`;
  }

  ngOnDestroy(): void {
    this.release();
  }

  protected typeLabel(type: string | null): string {
    return businessTypeLabel(type);
  }

  protected size(bytes: number): string {
    return formatFileSize(bytes);
  }

  /** Fetches the file with the admin's token and shows it inline (an object URL, released when replaced). */
  protected view(v: AdminVerificationDetail, document: VerificationDocument): void {
    this.release();
    this.viewer.set({ document, status: 'loading' });
    this.admin.verificationFile(v.userId, document.id).subscribe({
      next: (response) => {
        if (this.viewer()?.document.id !== document.id || !response.body) {
          return;
        }
        const objectUrl = URL.createObjectURL(response.body);
        this.viewer.set({
          document,
          status: 'ready',
          objectUrl,
          // A blob: URL we created from the API's file, never user-typed text.
          safeUrl: this.sanitizer.bypassSecurityTrustResourceUrl(objectUrl),
          blob: response.body,
          fileName: fileNameFrom(response, document.originalFileName),
        });
      },
      error: (err: unknown) => {
        if (this.viewer()?.document.id === document.id) {
          this.viewer.set({ document, status: 'error', error: errorMessage(err) });
        }
      },
    });
  }

  protected downloadCurrent(): void {
    const current = this.viewer();
    if (current?.blob) {
      saveBlob(current.blob, current.fileName ?? current.document.originalFileName);
    }
  }

  protected approve(v: AdminVerificationDetail): void {
    confirm(this.dialog, {
      title: 'Approve these documents?',
      message: `${v.companyName} will show “Documents verified” on their listings and deals, and gets an email.`,
      confirmLabel: 'Approve',
    })
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.busy.set('approve');
        this.actions.run(this.admin.approveVerification(v.userId), 'Documents approved.', (d) => this.updated(d), () => this.busy.set(null));
      });
  }

  protected reject(v: AdminVerificationDetail): void {
    askReason(this.dialog, {
      title: 'Reject these documents?',
      message: `Say what's wrong so ${v.companyName} can upload a better document. They see this on their profile (not in the email).`,
      confirmLabel: 'Reject',
      destructive: true,
    }).subscribe((reason) => {
      this.busy.set('reject');
      this.actions.run(this.admin.rejectVerification(v.userId, reason), 'Documents rejected.', (d) => this.updated(d), () => this.busy.set(null));
    });
  }

  private updated(detail: AdminVerificationDetail): void {
    this.detail.set(detail);
    const current = this.viewer();
    if (current) {
      // Keep the open document, with its new status.
      const doc = detail.documents.find((d) => d.id === current.document.id);
      if (doc) {
        this.viewer.set({ ...current, document: doc });
      }
    }
  }

  private release(): void {
    const url = this.viewer()?.objectUrl;
    if (url) {
      URL.revokeObjectURL(url);
    }
  }
}
