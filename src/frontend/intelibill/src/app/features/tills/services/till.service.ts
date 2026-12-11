import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { type Observable, defer, firstValueFrom } from 'rxjs';
import { API_BASE_URL } from '../../../core/auth/auth.constants';
import {
  scopedRequestContext,
  isScopeChangeError,
  assertCurrentScope,
} from '../../../core/context/scoped-request';
import type { ScopeOwner, ShopScope } from '../../../core/context/shop-scope';
import { ShopContextService } from '../../../core/context/shop-context.service';
import {
  type FinancialOperationLookup,
  FinancialOperationIntentService,
  requirePaymentOutcome,
} from '../../../core/services/financial-operation-intent.service';
import { TillDraftService } from './till-draft.service';
import type {
  Till,
  TillCapabilities,
  TillSession,
  TillSessionDetail,
  TillPage,
  TillActionPayload,
} from './till.models';
@Injectable({ providedIn: 'root' })
export class TillService {
  private readonly http = inject(HttpClient);
  private readonly drafts = inject(TillDraftService);
  private readonly intents = inject(FinancialOperationIntentService);
  private readonly context = inject(ShopContextService);
  private readonly base = `${API_BASE_URL}/tills`;
  capabilities() {
    return this.http.get<TillCapabilities>(`${this.base}/capabilities`);
  }
  members() {
    return this.http.get<
      { userId: string; firstName: string; lastName: string; email?: string | null; status: string }[]
    >(`${API_BASE_URL}/users`);
  }
  tills() {
    return this.http.get<Till[]>(this.base);
  }
  sessions(page = 1, state = '') {
    return this.http.get<TillPage<TillSession>>(`${this.base}/sessions`, {
      params: new HttpParams().set('page', page).set('pageSize', 20).set('state', state),
    });
  }
  detail(id: string, page = 1, pageSize = 20) {
    return this.http.get<TillSessionDetail>(`${this.base}/sessions/${encodeURIComponent(id)}`, {
      params: { page, pageSize },
    });
  }
  /** Frozen owner/action/target/payload commits before lookup or POST. Never discard unknown work. */
  // eslint-disable-next-line max-params, max-lines-per-function -- Keep positional defaults and deferred subscription behavior.
  execute<T>(
    requestOwner: ScopeOwner,
    action: string,
    target: string,
    cycle: string,
    payload: Record<string, unknown>,
    path: string,
    source = false,
    recover?: (response: unknown) => Promise<T>,
    recoverFrozen = false,
    invocationScope: ShopScope | null = this.context.scope(),
  ): Observable<T> {
    const owner = { userId: requestOwner.userId, shopId: requestOwner.shopId };
    const frozenPayload = structuredClone(payload);
    const invocation = invocationScope ? { ...invocationScope } : null;
    // eslint-disable-next-line complexity, max-lines-per-function -- Keep claim, proof lookup and replay in the same subscription.
    return defer(async () => {
      assertCurrentScope(this.context, owner, invocation);
      const prefix = `${action}:${target}:`;
      const all = await this.drafts.list(owner);
      assertCurrentScope(this.context, owner, invocation);
      const prior = all.find((x) => x.targetId.startsWith(prefix) && x.pending);
      let identity = prior?.targetId ?? `${prefix}${cycle}`;
      const current = prior ?? (await this.drafts.load(owner, identity));
      assertCurrentScope(this.context, owner, invocation);
      const priorPending = current?.pending;
      let recovery = !!priorPending;
      const payment = action === 'customer-payment' || action === 'supplier-payment';
      const complete = (response: T, key: string): T => {
        assertCurrentScope(this.context, owner, invocation);
        if (payment) this.intents.confirmMatching(owner, action, target, key);
        return response;
      };
      const externalKey =
        typeof frozenPayload['operationKey'] === 'string' ? frozenPayload['operationKey'] : null;
      const confirmedPayment = async () => {
        assertCurrentScope(this.context, owner, invocation);
        if (!payment || !externalKey) return null;
        const proof = await this.drafts.confirmation(owner, `${prefix}${cycle}`, externalKey);
        assertCurrentScope(this.context, owner, invocation);
        if (!proof) return null;
        // Older key-only proofs remain valid, but need an authorized receipt read for the response.
        let response: unknown;
        if (Object.prototype.hasOwnProperty.call(proof, 'response')) response = proof.response;
        else {
          assertCurrentScope(this.context, owner, invocation);
          try {
            const saved = await firstValueFrom(
              this.http.get<FinancialOperationLookup<T>>(
                `${API_BASE_URL}/financial-operations/${action}/${externalKey}`,
                { context: scopedRequestContext(owner) },
              ),
            );
            response = requirePaymentOutcome(saved, action, externalKey, target);
          } catch (error) {
            if (isScopeChangeError(error)) throw error;
            // A missing response cannot turn a verified old proof into a refusal/new payment.
            // eslint-disable-next-line preserve-caught-error -- Keep the original response out of the client-facing error.
            throw new Error('Confirmed operation response is not available yet.');
          }
        }
        return { response: response as T, key: externalKey };
      };
      const confirmed = await confirmedPayment();
      if (confirmed) return complete(confirmed.response, confirmed.key);
      assertCurrentScope(this.context, owner, invocation);
      let record;
      try {
        record = priorPending
          ? await this.drafts.claimRecovery(owner, identity, priorPending.operationKey, priorPending.payload)
          : await this.drafts.prepare(
              owner,
              identity,
              { payload: { ...frozenPayload, __requestPath: path } },
              current?.revision ?? 0,
            );
      } catch (error) {
        // Another tab may confirm between the read and atomic claim. Its immutable proof wins.
        const confirmed = await confirmedPayment();
        if (confirmed) return complete(confirmed.response, confirmed.key);
        throw error;
      }
      identity = record.targetId;
      // eslint-disable-next-line @typescript-eslint/no-non-null-assertion -- Preparation or recovery has frozen the pending operation.
      const pending = record.pending!;
      recovery ||= pending.status === 'unknown';
      if (this.hasPendingConflict(recovery, recoverFrozen, payment, externalKey, pending, frozenPayload))
        throw new PendingTillActionError(record.targetId, pending.operationKey, pending.payload);
      const frozenPath = pending.payload['__requestPath'];
      if (typeof frozenPath !== 'string') throw new Error('Frozen request path is missing.');
      const context = scopedRequestContext(owner);
      try {
        // Storage can outlive the scope that started this invocation, including A → B → A.
        // Only a fresh explicit recovery may dispatch under a later epoch.
        assertCurrentScope(this.context, owner, invocation);
        if (recovery && action !== 'reconciliation-resolution' && action !== 'payment-reversal') {
          const lookup = source
            ? `${API_BASE_URL}/financial-operations/${action}/${pending.operationKey}`
            : `${this.base}/operations/${action}/${pending.operationKey}`;
          let saved: FinancialOperationLookup<T> | null = null;
          try {
            assertCurrentScope(this.context, owner, invocation);
            saved = await firstValueFrom(this.http.get<FinancialOperationLookup<T>>(lookup, { context }));
          } catch (error) {
            // A disposition lookup can return a scoped authority refusal or a busy licence fence.
            // Surface that decision and keep the original pending request.
            const dispositionRefusal =
              action === 'batch-disposition' &&
              error instanceof HttpErrorResponse &&
              [401, 403, 409].includes(error.status);
            if (
              isScopeChangeError(error) ||
              dispositionRefusal ||
              (payment && !(error instanceof HttpErrorResponse && error.status === 404))
            )
              throw error;
          }
          if (saved) {
            const outcome = payment
              ? requirePaymentOutcome(saved, action, pending.operationKey, target)
              : saved.response;
            const proof = outcome as { saleReturnId?: string; saleId?: string };
            if (action === 'sale-return' && (!proof.saleReturnId || proof.saleId !== target))
              throw new Error('Return receipt identity mismatch.');
            if (
              action === 'sale-return-void' &&
              (proof.saleReturnId !== target ||
                !proof.saleId ||
                (pending.payload['__parentSaleId'] && proof.saleId !== pending.payload['__parentSaleId']))
            )
              throw new Error('Return void receipt identity mismatch.');
            // A recovery adapter may itself perform an authorized source read.
            assertCurrentScope(this.context, owner, invocation);
            const response = recover ? await recover(outcome) : outcome;
            await this.drafts.settle(owner, identity, pending.operationKey, 'confirmed', {
              response,
            });
            return complete(response, pending.operationKey);
          }
        }
        // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Rest destructuring strips these fields from the outgoing object.
        const { __requestPath: ignored, __parentSaleId: parent, ...body } = pending.payload;
        assertCurrentScope(this.context, owner, invocation);
        const response = await firstValueFrom(
          this.http.post<T>(`${API_BASE_URL}${frozenPath}`, body, { context }),
        );
        await this.drafts.settle(owner, identity, pending.operationKey, 'confirmed', { response });
        return complete(response, pending.operationKey);
      } catch (error) {
        await this.drafts.settleFailure(owner, identity, pending.operationKey, error, recovery);
        throw error;
      }
    });
  }

  private hasPendingConflict(
    recovery: boolean,
    recoverFrozen: boolean,
    payment: boolean,
    externalKey: string | null,
    pending: { operationKey: string; payload: TillActionPayload; status: 'sending' | 'unknown' },
    frozenPayload: Record<string, unknown>,
  ) {
    return (
      recovery &&
      !recoverFrozen &&
      ((payment && externalKey && externalKey !== pending.operationKey) ||
        !sameActionPayload(frozenPayload, pending.payload))
    );
  }
}

export class PendingTillActionError extends Error {
  constructor(
    readonly targetId: string,
    readonly operationKey: string,
    readonly frozenPayload: TillActionPayload,
  ) {
    super('tills.pendingRecovery');
  }
}
function sameActionPayload(left: unknown, right: unknown): boolean {
  const canonical = (value: unknown): unknown =>
    Array.isArray(value)
      ? value.map(canonical)
      : value && typeof value === 'object'
        ? Object.fromEntries(
            Object.entries(value)
              .filter(([key]) => !['operationKey', '__requestPath', '__parentSaleId'].includes(key))
              .sort(([a], [b]) => a.localeCompare(b))
              .map(([key, nested]) => [key, canonical(nested)]),
          )
        : value;
  return JSON.stringify(canonical(left)) === JSON.stringify(canonical(right));
}
