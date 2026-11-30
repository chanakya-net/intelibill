import { HttpErrorResponse } from '@angular/common/http';
import { effect, inject, type Signal } from '@angular/core';
import { AdminSessionService } from '../auth/admin-session.service';
import { ManualPaymentApi, type ManualPaymentView, type PaymentScope } from './manual-payment-api.service';

export const paymentRecordId = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

export interface Invocation {
  readonly scope: PaymentScope;
  readonly session: string;
  readonly current: () => boolean;
}

export function manualPreviewChanged(previous: ManualPaymentView, next: ManualPaymentView): boolean {
  return previous.order.snapshotHash !== next.order.snapshotHash || previous.status.payment !== next.status.payment ||
    previous.status.attemptId !== next.status.attemptId || previous.onlineFundsNeedReview !== next.onlineFundsNeedReview ||
    previous.status.restorationHeld !== next.status.restorationHeld || previous.receivingAccount?.id !== next.receivingAccount?.id ||
    previous.receivingAccount?.configurationVersion !== next.receivingAccount?.configurationVersion ||
    previous.receivingAccount?.evidencePolicyVersion !== next.receivingAccount?.evidencePolicyVersion;
}

/** Defer the read while a confirmation, recovery, or preview request is using the current order. */
export function watchManualPaymentView(host: {
  live: Signal<{ version: number; denied: boolean }>;
  busy: Signal<boolean>;
  allowed: Signal<boolean>;
  account: Signal<string>;
  order: Signal<string>;
  apply: (next: ManualPaymentView, invocation: Invocation) => Promise<void>;
  forget: () => void;
}): void {
  const api = inject(ManualPaymentApi);
  const identity = inject(AdminSessionService);
  let lastUpdate: object | undefined;
  effect(cleanup => {
    const update = host.live(), admin = identity.adminId(), session = identity.sessionId();
    const account = host.account(), order = host.order();
    if (host.busy() || !host.allowed() || !update.version || lastUpdate === update || !admin || !session ||
        !paymentRecordId.test(account) || !paymentRecordId.test(order)) return;
    let active = true;
    cleanup(() => { active = false; });
    const current = () => active && !host.busy() && host.allowed() && host.live() === update &&
      account === host.account() && order === host.order() && admin === identity.adminId() && session === identity.sessionId();
    const scope = { admin, account, order };
    void api.read(scope, session).then(async next => {
      if (!current()) return;
      await host.apply(next, { scope, session, current });
      if (current()) lastUpdate = update;
    }).catch((error: unknown) => {
      if (current() && error instanceof HttpErrorResponse && [401, 403, 404].includes(error.status)) host.forget();
    });
  });
}
