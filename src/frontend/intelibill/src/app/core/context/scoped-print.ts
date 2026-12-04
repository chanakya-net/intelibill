import { DestroyRef, inject } from '@angular/core';
import { ShopContextService } from './shop-context.service';

/** A queued print callback can outlive its component or the authority that prepared its document. */
export function injectScopedPrint(): () => void {
  const context = inject(ShopContextService);
  const destroy = inject(DestroyRef);
  const epoch = context.epoch();
  return () => {
    if (!destroy.destroyed && context.epoch() === epoch && !context.dataRestricted()) window.print();
  };
}

export function closePrintView(fallbackPath: string): void {
  const canGoBack = window.navigation?.canGoBack ?? window.history.length > 1;
  if (!window.opener && canGoBack) {
    window.history.back();
    return;
  }

  // A detached print tab may have no opener. An ordinary tab may refuse the close request.
  if (window.opener || window.history.length === 1) window.close();
  if (!window.closed) window.location.replace(fallbackPath);
}
