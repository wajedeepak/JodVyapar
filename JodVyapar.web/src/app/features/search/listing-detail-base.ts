import { HttpErrorResponse } from '@angular/common/http';
import { Directive, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';
import { Observable, Subject, catchError, map, merge, of, switchMap, tap } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { errorMessage } from '../../core/forms/form-errors';

export type DetailStatus = 'loading' | 'ready' | 'not-found' | 'error';

type LoadResult<T> = { status: 'ready'; detail: T } | { status: 'not-found' } | { status: 'error'; message: string };

/** Loads one public listing by the route `id`, with loading, not-found and error-with-Retry states. */
@Directive()
export abstract class ListingDetailBase<T> {
  private readonly title = inject(Title);
  protected readonly auth = inject(AuthService);

  /** Route parameter. */
  readonly id = input.required<string>();

  protected readonly status = signal<DetailStatus>('loading');
  protected readonly loadError = signal<string | null>(null);
  protected readonly detail = signal<T | null>(null);

  private readonly retry = new Subject<void>();

  protected abstract fetch(id: string): Observable<T>;
  protected abstract pageTitle(detail: T): string;

  constructor() {
    merge(toObservable(this.id), this.retry.pipe(map(() => this.id())))
      .pipe(
        tap(() => {
          this.status.set('loading');
          this.loadError.set(null);
        }),
        switchMap((id) =>
          this.fetch(id).pipe(
            map((detail): LoadResult<T> => ({ status: 'ready', detail })),
            catchError((err: unknown) =>
              of<LoadResult<T>>(
                err instanceof HttpErrorResponse && (err.status === 404 || err.status === 400)
                  ? { status: 'not-found' }
                  : { status: 'error', message: errorMessage(err) },
              ),
            ),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.status.set(result.status);
        if (result.status === 'ready') {
          this.detail.set(result.detail);
          this.title.setTitle(`${this.pageTitle(result.detail)} | JodVyapar`);
        } else if (result.status === 'error') {
          this.loadError.set(result.message);
        }
      });
  }

  protected isOwn(ownerId: string): boolean {
    return this.auth.currentUser()?.id === ownerId;
  }

  protected reload(): void {
    this.retry.next();
  }
}
