import { HttpErrorResponse } from '@angular/common/http';
import { effect, inject, type Signal } from '@angular/core';
import { problemCode } from '@intelibill/api';
import { AdminSessionService } from '../auth/admin-session.service';
import {
  ManualPaymentApi,
  type ManualPaymentCommand,
  type ManualPaymentView,
  type PaymentScope,
} from './manual-payment-api.service';

export const paymentRecordId = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

export function buildManualPaymentCommand(
  view: ManualPaymentView,
  fields: FormData,
): ManualPaymentCommand | null {
  const receiving = view.receivingAccount;
  if (!receiving) {
    return null;
  }
  const local = String(fields.get('receivedAt'));
  const received = Date.parse(local + (local.length === 16 ? ':00' : '') + '+05:30');
  if (!Number.isFinite(received)) {
    return null;
  }
  return {
    operationKey: crypto.randomUUID(),
    expectedRevision: view.order.revision,
    snapshotHash: view.order.snapshotHash,
    receivingAccountId: receiving.id,
    configurationVersion: receiving.configurationVersion,
    reference: String(fields.get('reference')).trim(),
    evidence: String(fields.get('evidence')).trim(),
    receivedAt: new Date(received).toISOString(),
    amountPaise: Number(fields.get('amountPaise')),
    currency: view.order.currency,
    reason: String(fields.get('reason')).trim(),
    verified: false,
  };
}

export function classifyManualPaymentError(error: unknown): {
  readonly recentMfa: boolean;
  readonly rejected: boolean;
  readonly referenceConflict: boolean;
} {
  const code = error instanceof HttpErrorResponse ? problemCode(error.error) : null;
  return {
    recentMfa: code === 'ManualPayment.RecentMfaRequired',
    referenceConflict: code === 'ManualPayment.ReferenceConflict',
    rejected:
      code === 'ManualPayment.Invalid'
      || code === 'ManualPayment.ReferenceConflict'
      || code === 'Billing.CheckoutSourceChanged',
  };
}

export function manualPaymentErrorKey(
  classification: { readonly recentMfa: boolean; readonly rejected: boolean; readonly referenceConflict: boolean },
  hasPending: boolean,
): string {
  if (classification.recentMfa) return 'resolution.payments.errors.recentMfa';
  if (hasPending) return 'resolution.payments.errors.unresolved';
  if (classification.referenceConflict) return 'resolution.payments.errors.referenceConflict';
  return classification.rejected ? 'resolution.payments.errors.rejected' : 'resolution.payments.errors.unavailable';
}

export async function fetchVerifiedPaymentRouting(
  api: ManualPaymentApi,
  invocation: Invocation,
  attempt: string,
) {
  const detail = await api.routing(invocation.scope, invocation.session);
  if (!invocation.current()) return null;
  if (
    detail.schemaVersion !== 1
    || detail.accountId !== invocation.scope.account
    || detail.orderId !== invocation.scope.order
    || detail.attemptId !== attempt
  ) {
    throw new Error('Unexpected payment routing identity');
  }
  return detail;
}

export interface SubmittedManualPayment {
  readonly receipt: import('./manual-payment-api.service').ManualPaymentReceipt;
  readonly view: ManualPaymentView;
  readonly clearedPending: boolean;
}

export async function submitManualPayment(
  api: ManualPaymentApi,
  drafts: { settle(scope: PaymentScope, operationKey: string): Promise<void> },
  invocation: Invocation,
  command: ManualPaymentCommand,
  lookup: boolean,
): Promise<SubmittedManualPayment | null> {
  const { scope, session, current } = invocation;
  const receipt = lookup
    ? await api.recover(scope, session, command.operationKey)
    : await api.confirm(scope, session, command);
  if (receipt.operationKey !== command.operationKey || receipt.adminId !== scope.admin) {
    throw new Error('Unexpected receipt identity');
  }
  const held = receipt.reviewReason === 'RestorationPending' ? await api.read(scope, session) : null;
  const clearedPending = !held?.status.restorationHeld;
  if (clearedPending) await drafts.settle(scope, command.operationKey);
  if (!current()) return null;
  const view = held ?? (await api.read(scope, session));
  if (!current()) return null;
  return { receipt, view, clearedPending };
}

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
