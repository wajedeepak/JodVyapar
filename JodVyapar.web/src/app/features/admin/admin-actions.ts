import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Observable } from 'rxjs';

import { errorMessage } from '../../core/forms/form-errors';

/** The API's message for a failed admin action: the first field error of a 400, else the ProblemDetails text. */
export function adminErrorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse && err.status === 400) {
    const errors = (err.error as { errors?: Record<string, string[]> } | null)?.errors;
    const first = errors ? Object.values(errors)[0]?.[0] : undefined;
    if (first) {
      return first;
    }
  }
  return errorMessage(err);
}

/**
 * Runs an admin action and reports the outcome in a snackbar: the success text, or the API's own message (409s
 * such as "Admins can't be suspended" carry a clear detail). The page shows the returned result.
 */
@Injectable({ providedIn: 'root' })
export class AdminActionRunner {
  private readonly snackBar = inject(MatSnackBar);

  run<T>(request: Observable<T>, done: string, onSuccess: (result: T) => void, onSettled?: () => void): void {
    request.subscribe({
      next: (result) => {
        onSuccess(result);
        onSettled?.();
        this.snackBar.open(done, 'OK', { duration: 4000 });
      },
      error: (err: unknown) => {
        onSettled?.();
        this.snackBar.open(adminErrorMessage(err), 'OK', { duration: 6000 });
      },
    });
  }
}
