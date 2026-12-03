import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { filter } from 'rxjs';

import { fileNameFrom, formatFileSize, saveBlob } from '../../core/files/download';
import { errorMessage, firstErrorMessage } from '../../core/forms/form-errors';
import {
  BusinessType,
  DOCUMENT_ACCEPT,
  DOCUMENT_CONTENT_TYPES,
  MyVerification,
  VerificationDocument,
} from '../../core/profile/profile.models';
import { ProfileService } from '../../core/profile/profile.service';
import { AlertBanner, PrimaryButton, Skeleton, VerificationStatusChip, confirm } from '../../shared/ui';

type LoadStatus = 'loading' | 'ready' | 'error';

const DOCUMENT_EXTENSIONS = ['.pdf', '.jpg', '.jpeg', '.png'];

/** A browser-side check before uploading (the API also checks the content). Null when the file is fine. */
export function documentFileProblem(file: File, maxMegabytes: number): string | null {
  const name = file.name.toLowerCase();
  const typeOk = DOCUMENT_CONTENT_TYPES.includes(file.type) && DOCUMENT_EXTENSIONS.some((ext) => name.endsWith(ext));
  if (!typeOk) {
    return 'Please choose a PDF, JPG or PNG file.';
  }
  if (file.size === 0) {
    return 'This file is empty.';
  }
  return file.size > maxMegabytes * 1024 * 1024 ? `The file must be ${maxMegabytes} MB or smaller.` : null;
}

/**
 * My Profile's "Verification" card: an alternative to a GSTIN (for farmers and others without GST). Shows the
 * status, the rejection reason, the documents (download own, remove while pending or rejected) and, until
 * approved, an upload form: document type, a file by tap or drag and drop (name and size shown, removable).
 * Verification is trust signalling only: nothing is blocked without it.
 */
@Component({
  selector: 'app-verification-card',
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIcon,
    MatSelectModule,
    AlertBanner,
    PrimaryButton,
    Skeleton,
    VerificationStatusChip,
  ],
  template: `
    <div class="head">
      <h2 class="title" id="verification-heading">Verification</h2>
      @if (data(); as v) {
        <app-verification-status-chip [status]="v.status" />
      }
    </div>

    @switch (status()) {
      @case ('loading') {
        <div aria-busy="true" class="jv-stack">
          <span class="jv-sr-only" role="status">Loading verification…</span>
          <app-skeleton width="80%" />
          <app-skeleton shape="block" />
        </div>
      }

      @case ('error') {
        <app-alert-banner type="error" title="Couldn't load your verification">
          <p>{{ loadError() }}</p>
          <button mat-button type="button" class="jv-banner-action" (click)="load()">Retry</button>
        </app-alert-banner>
      }

      @case ('ready') {
        @if (data(); as v) {
          @switch (v.status) {
            @case ('Approved') {
              <p>
                Your business documents are verified. Buyers and sellers see <strong>Documents verified</strong> on your
                listings and deals. We never show the document itself.
              </p>
            }
            @case ('Pending') {
              <p>Thanks. We're checking your documents, usually within 2 working days. We'll email you when it's done.</p>
            }
            @case ('Rejected') {
              <app-alert-banner type="warning" title="We couldn't verify your documents">
                @if (v.rejectionReason; as reason) {
                  <p>{{ reason }}</p>
                }
                <p>Upload a different document from the list below.</p>
              </app-alert-banner>
            }
            @default {
              <p>
                GSTIN is optional. If you don't have one, upload a business document and we'll verify it. Verified
                businesses show <strong>Documents verified</strong> to buyers and sellers, so they trust you sooner.
              </p>
            }
          }

          @if (businessType() === 'Farmer' && v.status !== 'Approved') {
            <p class="tip"><mat-icon aria-hidden="true">agriculture</mat-icon>For farmers, a land record or an FPO certificate works best.</p>
          }

          @if (actionError(); as message) {
            <app-alert-banner type="error" [dismissible]="true" (dismissed)="actionError.set(null)">{{ message }}</app-alert-banner>
          }

          @if (v.documents.length) {
            <ul class="documents" aria-label="Your documents">
              @for (doc of v.documents; track doc.id) {
                <li class="document">
                  <mat-icon class="file-icon" aria-hidden="true">{{ doc.contentType === 'application/pdf' ? 'picture_as_pdf' : 'image' }}</mat-icon>
                  <div class="document-body">
                    <p class="file-name">{{ doc.originalFileName }}</p>
                    <p class="muted small">{{ doc.documentTypeLabel }} · {{ size(doc.sizeBytes) }} · uploaded {{ doc.createdAt | date: 'd MMM y' }}</p>
                    @if (doc.status === 'Rejected' && doc.rejectionReason; as reason) {
                      <p class="small reason">{{ reason }}</p>
                    }
                  </div>
                  <app-verification-status-chip [status]="doc.status" />
                  <div class="document-actions">
                    <button mat-button type="button" class="jv-compact-action" [disabled]="busyId() === doc.id" (click)="download(doc)">
                      Download<span class="jv-sr-only"> {{ doc.originalFileName }}</span>
                    </button>
                    @if (doc.status !== 'Approved') {
                      <button mat-button type="button" class="jv-compact-action danger" [disabled]="busyId() === doc.id" (click)="remove(doc)">
                        Remove<span class="jv-sr-only"> {{ doc.originalFileName }}</span>
                      </button>
                    }
                  </div>
                </li>
              }
            </ul>
          }

          @if (v.status !== 'Approved') {
            @if (activeCount() >= v.maxDocuments) {
              <p class="muted small">You have {{ v.maxDocuments }} documents waiting for review. Remove one to add another.</p>
            } @else {
              <form class="upload" (submit)="upload($event)" novalidate aria-labelledby="upload-heading">
                <h3 id="upload-heading" class="upload-title">Add a document</h3>
                <mat-form-field>
                  <mat-label>Document type</mat-label>
                  <mat-select [formControl]="documentType">
                    @for (type of v.documentTypes; track type.key) {
                      <mat-option [value]="type.key">{{ type.label }}</mat-option>
                    }
                  </mat-select>
                  <mat-hint>{{ v.hint }}</mat-hint>
                  @if (documentType.touched && documentType.invalid) {
                    <mat-error>Please choose the document type.</mat-error>
                  }
                </mat-form-field>

                @if (file(); as chosen) {
                  <div class="chosen">
                    <mat-icon aria-hidden="true">description</mat-icon>
                    <span class="file-name">{{ chosen.name }}</span>
                    <span class="muted small">{{ size(chosen.size) }}</span>
                    <button mat-icon-button type="button" [attr.aria-label]="'Remove ' + chosen.name" (click)="clearFile()">
                      <mat-icon aria-hidden="true">close</mat-icon>
                    </button>
                  </div>
                } @else {
                  <div
                    class="dropzone"
                    [class.is-over]="dragging()"
                    (dragover)="onDragOver($event)"
                    (dragleave)="dragging.set(false)"
                    (drop)="onDrop($event)"
                  >
                    <mat-icon aria-hidden="true">upload_file</mat-icon>
                    <button mat-stroked-button type="button" (click)="openFilePicker()">Choose a file</button>
                    <p class="muted small">Or drag it here. PDF, JPG or PNG, up to {{ v.maxMegabytes }} MB.</p>
                  </div>
                }
                <input #fileInput type="file" hidden [attr.accept]="accept" (change)="onFileChosen($event)" />
                @if (fileError(); as message) {
                  <p class="jv-field-error" role="alert">{{ message }}</p>
                }

                <div>
                  <app-primary-button type="submit" label="Upload document" loadingLabel="Uploading…" [loading]="uploading()" />
                </div>
              </form>
            }
          }
        }
      }
    }
  `,
  styles: `
    @use 'breakpoints' as bp;

    :host {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-4);
      padding: var(--jv-space-5);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface);

      @include bp.up(sm) {
        padding: var(--jv-space-6);
      }
    }
    .head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--jv-space-2);
    }
    .title {
      font-size: var(--jv-font-size-lg);
    }
    .muted {
      color: var(--jv-color-text-muted);
    }
    .small {
      font-size: var(--jv-font-size-sm);
    }
    .tip {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);
      color: var(--jv-color-text-muted);
      font-size: var(--jv-font-size-sm);
    }
    .documents {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .document {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr) auto;
      align-items: start;
      gap: var(--jv-space-2) var(--jv-space-3);
      padding: var(--jv-space-3);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-md);
    }
    .file-icon {
      color: var(--jv-color-text-muted);
    }
    .file-name {
      font-weight: var(--jv-font-weight-medium);
      overflow-wrap: anywhere;
    }
    .reason {
      color: var(--jv-color-warning);
      overflow-wrap: anywhere;
    }
    .document-actions {
      grid-column: 2 / -1;
      display: flex;
      flex-wrap: wrap;
      gap: var(--jv-space-2);
    }
    .danger {
      color: var(--jv-color-error);
    }
    .upload {
      display: flex;
      flex-direction: column;
      gap: var(--jv-space-3);
      padding-top: var(--jv-space-2);
      border-top: var(--jv-border-width) solid var(--jv-color-border);
    }
    .upload-title {
      font-size: var(--jv-font-size-md);
    }
    mat-form-field {
      width: 100%;

      @include bp.up(sm) {
        max-width: var(--jv-card-width);
      }
    }
    .dropzone {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--jv-space-2);
      padding: var(--jv-space-5);
      border: var(--jv-border-width-strong) dashed var(--jv-color-border-strong);
      border-radius: var(--jv-radius-lg);
      background: var(--jv-color-surface-muted);
      text-align: center;
      transition: var(--jv-transition-colors);

      &.is-over {
        border-color: var(--jv-color-primary);
        background: var(--jv-color-primary-soft);
      }
      mat-icon {
        color: var(--jv-color-text-muted);
      }
    }
    .chosen {
      display: flex;
      align-items: center;
      gap: var(--jv-space-2);
      padding: var(--jv-space-2) var(--jv-space-3);
      border: var(--jv-border-width) solid var(--jv-color-border);
      border-radius: var(--jv-radius-md);
      min-width: 0;

      .file-name {
        flex: 1 1 auto;
        min-width: 0;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { role: 'region', 'aria-labelledby': 'verification-heading' },
})
export class VerificationCard {
  private readonly profileService = inject(ProfileService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  /** Farmers get a hint about land records and FPO certificates. */
  readonly businessType = input<BusinessType | null>(null);

  protected readonly accept = DOCUMENT_ACCEPT;
  protected readonly status = signal<LoadStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly data = signal<MyVerification | null>(null);
  protected readonly actionError = signal<string | null>(null);
  protected readonly busyId = signal<string | null>(null);
  protected readonly uploading = signal(false);
  protected readonly dragging = signal(false);
  protected readonly file = signal<File | null>(null);
  protected readonly fileError = signal<string | null>(null);

  protected readonly documentType = new FormControl('', { nonNullable: true, validators: Validators.required });

  /** Pending and approved documents count toward the limit; rejected ones don't. */
  protected readonly activeCount = computed(() => (this.data()?.documents ?? []).filter((d) => d.status !== 'Rejected').length);

  private readonly fileInput = viewChild<ElementRef<HTMLInputElement>>('fileInput');

  constructor() {
    this.load();
  }

  protected load(): void {
    this.status.set('loading');
    this.loadError.set(null);
    this.profileService
      .getVerification()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.data.set(data);
          this.status.set('ready');
        },
        error: (err: unknown) => {
          this.loadError.set(errorMessage(err));
          this.status.set('error');
        },
      });
  }

  protected size(bytes: number): string {
    return formatFileSize(bytes);
  }

  protected openFilePicker(): void {
    this.fileInput()?.nativeElement.click();
  }

  protected onFileChosen(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.choose(input.files?.[0] ?? null);
    // Allows choosing the same file again after removing it.
    input.value = '';
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    this.choose(event.dataTransfer?.files?.[0] ?? null);
  }

  protected clearFile(): void {
    this.file.set(null);
    this.fileError.set(null);
  }

  protected upload(event: Event): void {
    event.preventDefault();
    const file = this.file();
    this.documentType.markAsTouched();
    if (!file) {
      this.fileError.set('Please choose a file.');
    }
    if (this.documentType.invalid || !file || this.uploading()) {
      return;
    }

    this.uploading.set(true);
    this.actionError.set(null);
    this.profileService.uploadDocument(file, this.documentType.value).subscribe({
      next: (data) => {
        this.uploading.set(false);
        this.data.set(data);
        this.file.set(null);
        this.documentType.reset();
        this.snackBar.open('Document uploaded. We will review it soon.', 'OK', { duration: 5000 });
      },
      error: (err: unknown) => {
        this.uploading.set(false);
        const message = firstErrorMessage(err);
        if (err instanceof HttpErrorResponse && err.status === 400) {
          this.fileError.set(message);
        } else {
          this.actionError.set(message);
          if (err instanceof HttpErrorResponse && err.status === 409) {
            this.load();
          }
        }
      },
    });
  }

  protected download(doc: VerificationDocument): void {
    this.busyId.set(doc.id);
    this.profileService.documentFile(doc.id).subscribe({
      next: (response) => {
        this.busyId.set(null);
        if (response.body) {
          saveBlob(response.body, fileNameFrom(response, doc.originalFileName));
        }
      },
      error: (err: unknown) => {
        this.busyId.set(null);
        this.actionError.set(`Couldn't download the document. ${errorMessage(err)}`);
      },
    });
  }

  protected remove(doc: VerificationDocument): void {
    confirm(this.dialog, {
      title: 'Remove this document?',
      message: `${doc.originalFileName} will be deleted. You can upload another one.`,
      confirmLabel: 'Remove',
    })
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.busyId.set(doc.id);
        this.actionError.set(null);
        this.profileService.deleteDocument(doc.id).subscribe({
          next: (data) => {
            this.busyId.set(null);
            this.data.set(data);
            this.snackBar.open('Document removed.', 'OK', { duration: 4000 });
          },
          error: (err: unknown) => {
            this.busyId.set(null);
            this.actionError.set(errorMessage(err));
            this.load();
          },
        });
      });
  }

  private choose(file: File | null): void {
    if (!file) {
      return;
    }
    const problem = documentFileProblem(file, this.data()?.maxMegabytes ?? 5);
    this.fileError.set(problem);
    this.file.set(problem ? null : file);
  }
}
