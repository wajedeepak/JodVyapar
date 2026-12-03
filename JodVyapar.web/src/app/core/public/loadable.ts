import { Signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { BehaviorSubject, Observable, catchError, map, of, startWith, switchMap } from 'rxjs';

import { errorMessage } from '../forms/form-errors';

export type LoadStatus = 'loading' | 'ready' | 'error';

export interface Loadable<T> {
  status: LoadStatus;
  value: T;
  error: string | null;
}

export interface LoadableRef<T> {
  state: Signal<Loadable<T>>;
  reload(): void;
}

/**
 * A request as a signal with loading, ready and error states, and a reload. Call it in an injection context (a field
 * initializer or constructor); the request starts at once and again on each reload.
 */
export function loadable<T>(request: () => Observable<T>, empty: T): LoadableRef<T> {
  const trigger = new BehaviorSubject<void>(undefined);
  const loading: Loadable<T> = { status: 'loading', value: empty, error: null };
  const state = toSignal(
    trigger.pipe(
      switchMap(() =>
        request().pipe(
          map((value): Loadable<T> => ({ status: 'ready', value, error: null })),
          catchError((err: unknown) => of<Loadable<T>>({ status: 'error', value: empty, error: errorMessage(err) })),
          startWith(loading),
        ),
      ),
    ),
    { initialValue: loading },
  );
  return { state, reload: () => trigger.next() };
}
