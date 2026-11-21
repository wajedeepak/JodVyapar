import { DOCUMENT } from '@angular/common';
import { inject } from '@angular/core';
import { EMPTY, Observable, distinctUntilChanged, fromEvent, map, startWith, switchMap, timer } from 'rxjs';

/** How often deal data is refreshed while the page is visible (no SignalR; see CLAUDE.md). */
export const DEAL_POLL_MS = 30_000;

/**
 * Ticks every `intervalMs` while the browser tab is visible (the caller does its own first load), stops
 * while the tab is hidden, and ticks at once when it becomes visible again. Call in an injection context.
 */
export function pollWhileVisible(intervalMs = DEAL_POLL_MS): Observable<number> {
  const document = inject(DOCUMENT);
  return fromEvent(document, 'visibilitychange').pipe(
    startWith(null),
    map(() => document.visibilityState !== 'hidden'),
    distinctUntilChanged(),
    switchMap((visible, index) => (visible ? timer(index === 0 ? intervalMs : 0, intervalMs) : EMPTY)),
  );
}
