import { Type, inject } from '@angular/core';
import { MAT_BOTTOM_SHEET_DATA, MatBottomSheet, MatBottomSheetRef } from '@angular/material/bottom-sheet';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { Observable } from 'rxjs';

/** The `md` breakpoint from styles/_breakpoints.scss: dialogs from here, bottom sheets below. */
const WIDE_QUERY = '(min-width: 960px)';

/**
 * Opens `component` as a centred dialog on wide screens and as a bottom sheet on phones. Emits the
 * result it closed with, or undefined when dismissed. The component reads its data and closes itself
 * with {@link injectOverlay}.
 */
export function openResponsive<D, R>(
  dialog: MatDialog,
  sheet: MatBottomSheet,
  component: Type<unknown>,
  data: D,
): Observable<R | undefined> {
  const wide = typeof window !== 'undefined' && window.matchMedia?.(WIDE_QUERY).matches;
  return wide
    ? dialog.open<unknown, D, R>(component, { data, maxWidth: '95vw', autoFocus: 'first-tabbable' }).afterClosed()
    : sheet.open<unknown, D, R>(component, { data, autoFocus: 'first-tabbable' }).afterDismissed();
}

/** Inside a component opened by {@link openResponsive}: its data and a `close(result?)` that works either way. */
export function injectOverlay<D, R>(): { data: D; close: (result?: R) => void } {
  const dialogRef = inject<MatDialogRef<unknown, R>>(MatDialogRef, { optional: true });
  const sheetRef = inject<MatBottomSheetRef<unknown, R>>(MatBottomSheetRef, { optional: true });
  const data = (inject<D>(MAT_DIALOG_DATA, { optional: true }) ?? inject<D>(MAT_BOTTOM_SHEET_DATA, { optional: true })) as D;
  return {
    data,
    close: (result?: R) => (dialogRef ? dialogRef.close(result) : sheetRef?.dismiss(result)),
  };
}
