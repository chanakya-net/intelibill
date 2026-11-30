import { effect, inject, Injectable, signal, untracked } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { HubConnectionState, type ISubscription } from '@microsoft/signalr';
import { catchError, defer, distinctUntilChanged, EMPTY, finalize, Observable, retry, share, switchMap, throwError, timer } from 'rxjs';

import { HUB_BASE_URL } from '../../../core/auth/auth.constants';
import { AuthService } from '../../../core/auth/auth.service';
import type { AuthResult } from '../../../core/auth/auth.models';
import { HubConnectionFactory } from '../../../core/services/hub-connection.factory';

interface BillingStamp {
  readonly catalogue: string;
  readonly account: string | null;
  readonly memberships?: string | null;
}

export interface BillingInvalidation {
  readonly catalogue: boolean;
  readonly account: boolean;
  readonly memberships?: boolean;
}

function refused(error: unknown): boolean {
  const code = (error as { statusCode?: number } | undefined)?.statusCode;
  return code === 401 || code === 403;
}

function authorityEnded(error: unknown): boolean {
  return error instanceof Error && ['Billing.AccessDenied', 'Billing.SessionInvalid'].some(
    code => error.message === code || error.message.endsWith(`HubException: ${code}`),
  );
}

function sameSession(a: AuthResult | null, b: AuthResult | null): boolean {
  return a?.user.id === b?.user.id && a?.sessionId === b?.sessionId && a?.accessToken === b?.accessToken;
}

/** One authenticated stream per watched account, shared by the active billing page and its children. */
@Injectable()
export class BillingRealtime {
  private readonly auth = inject(AuthService);
  private readonly connections = inject(HubConnectionFactory);
  private readonly session$ = toObservable(this.auth.session).pipe(distinctUntilChanged(sameSession));
  private readonly active = new Map<string | null, Observable<BillingInvalidation>>();

  watch(account: string | null): Observable<BillingInvalidation> {
    return defer(() => {
      const existing = this.active.get(account);
      if (existing) return existing;

      const updates = this.session$.pipe(
        switchMap(session => session ? this.connect(session, account) : EMPTY),
        finalize(() => this.active.delete(account)),
        share(),
      );
      this.active.set(account, updates);
      return updates;
    });
  }

  private connect(session: AuthResult, account: string | null): Observable<BillingInvalidation> {
    return new Observable<BillingInvalidation>(subscriber => {
      const current = () => !subscriber.closed && sameSession(session, this.auth.session());
      const connection = this.connections.createStreaming({
        url: `${HUB_BASE_URL}/hubs/billing-updates`,
        accessTokenFactory: () => current() ? session.accessToken : '',
        retryPolicy: {
          nextRetryDelayInMilliseconds: ({ previousRetryCount, retryReason }) =>
            !current() || refused(retryReason) ? null : Math.min(30_000, 2_000 * 2 ** previousRetryCount),
        },
      });
      let stream: ISubscription<BillingStamp> | undefined;
      let generation = 0;

      const watch = () => {
        const run = ++generation;
        stream?.dispose();
        if (!current()) return;
        let previous: BillingStamp | undefined;
        const ended = (error?: Error) => {
          // SignalR reports a broken stream before switching the socket into its reconnect state.
          queueMicrotask(() => {
            if (run !== generation || !current()) return;
            if (authorityEnded(error)) {
              subscriber.next(account === null
                ? { catalogue: false, account: false, memberships: true }
                : { catalogue: false, account: true });
              subscriber.complete();
              return;
            }
            if (connection.state === HubConnectionState.Connected) subscriber.error(error);
          });
        };
        stream = connection.stream<BillingStamp>('WatchBilling', account).subscribe({
          next: stamp => {
            if (run !== generation || !current()) return;
            const catalogue = previous?.catalogue !== stamp.catalogue;
            const accountChanged = account !== null && previous?.account !== stamp.account;
            const memberships = account === null && !!stamp.memberships && previous?.memberships !== stamp.memberships;
            previous = stamp;
            if (memberships) subscriber.next({ catalogue, account: accountChanged, memberships });
            else if (catalogue || accountChanged) subscriber.next({ catalogue, account: accountChanged });
          },
          complete: ended,
          error: ended,
        });
      };

      connection.onreconnected(watch);
      connection.onclose(reason => {
        if (current()) subscriber.error(reason);
      });
      void connection.start().then(watch, reason => subscriber.error(reason));

      return () => {
        generation++;
        stream?.dispose();
        void connection.stop().catch(() => undefined);
      };
    }).pipe(
      retry({
        count: Infinity,
        resetOnSuccess: true,
        delay: (error, count) => refused(error) ? throwError(() => error) : timer(Math.min(30_000, 2_000 * 2 ** (count - 1))),
      }),
      // An unauthorized hub session can only recover after AuthService installs a fresh session.
      catchError(() => EMPTY),
    );
  }
}

/** Undefined represents a page without a current scope. Null watches the public catalogue only. */
export function watchBillingChanges(
  account: () => string | null | undefined,
  onChange: (update: BillingInvalidation) => void,
  options?: { readonly blocked?: () => boolean; readonly loadOnMount?: () => boolean },
): void {
  const realtime = inject(BillingRealtime, { optional: true });
  if (!realtime) return;
  const pending = signal<BillingInvalidation | null>(null);
  effect(cleanup => {
    const id = account();
    pending.set(null);
    if (id === undefined) return;
    if (options?.loadOnMount?.()) pending.set({ catalogue: true, account: id !== null });
    const subscription = realtime.watch(id).subscribe({
      next: update => untracked(() => {
        if (account() !== id) return;
        pending.update(previous => ({
          catalogue: update.catalogue || !!previous?.catalogue,
          account: update.account || !!previous?.account,
          memberships: update.memberships || previous?.memberships,
        }));
      }),
    });
    cleanup(() => subscription.unsubscribe());
  });
  effect(() => {
    const update = pending();
    if (!update || options?.blocked?.()) return;
    pending.set(null);
    untracked(() => onChange(update));
  });
}
