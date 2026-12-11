import { AdminLookupHttp } from './admin-lookup-http';
import { computed, inject, type Signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { catchError, concatMap, defer, from, of, scan, switchMap } from 'rxjs';
import { AdminSessionService } from '../auth/admin-session.service';

interface Target {
  readonly accountId: string | null;
  readonly orderId?: string | null;
}

interface Descriptor extends Target {
  readonly accountName: string;
  readonly accountReference: string;
  readonly orderName?: string | null;
  readonly orderReference?: string | null;
}

function key(target: Target): string {
  return [target.accountId, target.orderId].join('/');
}

/** Resolve only rows the page has loaded. Cancel requests on navigation, page replacement or authority change. */
export function injectRowDescriptors(purpose: string, rows: Signal<readonly Target[]>) {
  const lookup = inject(AdminLookupHttp);
  const admin = inject(AdminSessionService);
  const request = computed(() => {
    const targets = new Map<string, Target>();
    for (const row of rows()) {
      if (row.accountId) targets.set(key(row), { accountId: row.accountId, orderId: row.orderId ?? null });
    }
    return {
      session: admin.sessionId(), actor: admin.adminId(), grants: admin.capabilities(), targets: [...targets.values()],
    };
  });
  const results = toSignal(toObservable(request).pipe(switchMap(scope => {
    const empty = { scope, entries: new Map<string, Descriptor>() };
    if (!scope.actor || !scope.session || !scope.grants.length || !scope.targets.length) return of(empty);
    const session = scope.session;
    return defer(() => {
      const pages: Target[][] = [];
      for (let i = 0; i < scope.targets.length; i += 100) pages.push(scope.targets.slice(i, i + 100));
      return from(pages).pipe(
        concatMap(targets => lookup.read<{ items: Descriptor[] }>('/api/admin/lookups/descriptors', { purpose, targets }, session)),
        scan((previous, response) => {
          const entries = new Map(previous.entries);
          for (const item of response.items) entries.set(key(item), item);
          return { scope, entries };
        }, empty),
      );
    }).pipe(catchError(() => of(empty)));
  })));
  return (row: Target): Descriptor | undefined => {
    const result = results();
    return result?.scope === request() ? result.entries.get(key(row)) : undefined;
  };
}
