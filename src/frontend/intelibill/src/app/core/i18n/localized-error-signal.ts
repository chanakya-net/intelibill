import { signal, type Signal } from '@angular/core';
import type { LocalizedError } from './api-error-message.service';

/** Preserve the reactive source for facades that support localized errors. */
export function localizedErrorSignal(
  source: Signal<LocalizedError | undefined> | undefined,
): Signal<LocalizedError | undefined> {
  if (source == null) return signal<LocalizedError | undefined>(undefined);
  return source;
}
