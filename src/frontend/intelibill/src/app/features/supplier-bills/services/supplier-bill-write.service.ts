import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import type { SupplierBillPreviewRequest, SupplierBillWriteResult } from '@intelibill/api';
import { firstValueFrom } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { FinancialActionDraftStore, type FinancialDraftRecord } from '../../../core/services/financial-action-draft-store';
import { SupplierBillService, type BillWriteIntent } from './supplier-bill.service';

type BillWriteDraft =
  | { readonly kind: 'record'; readonly request: SupplierBillPreviewRequest }
  | { readonly kind: 'void'; readonly billId: string; readonly reason: string };
type SavedBill = FinancialDraftRecord<BillWriteDraft, BillWriteIntent>;
type RecoveryAction = 'check' | 'retry';

const RECORD_PREFIX = 'record:';
const voidTarget = (billId: string) => `void:${billId}`;

@Injectable()
export class SupplierBillWriteSession {
  private readonly context = inject(ShopContextService);
  private readonly api = inject(SupplierBillService);
  private readonly errors = inject(ApiErrorMessageService);
  private readonly store = new FinancialActionDraftStore<BillWriteDraft, BillWriteIntent>({
    namespace: 'intelibill.supplier-bill-drafts',
    diagnosticName: 'Supplier bill draft',
    conflict: () => new Error('The supplier bill draft changed in another tab.'),
    pendingPrefix: (target) => target.startsWith(RECORD_PREFIX) ? RECORD_PREFIX : undefined,
    payload: (draft, operationKey) => ({
      operationKey,
      payload: draft.kind === 'record'
        ? { kind: 'record', request: { ...draft.request, operationKey } }
        : { kind: 'void', billId: draft.billId, request: { reason: draft.reason, operationKey } },
    }),
  });
  private view = 0;
  private readonly current = signal<SavedBill | null>(null);
  private readonly status = signal(false);
  private readonly error = signal('');
  private readonly initialized = signal(false);

  readonly pending = this.current.asReadonly();
  readonly busy = this.status.asReadonly();
  readonly errorKey = this.error.asReadonly();
  readonly ready = this.initialized.asReadonly();

  constructor() {
    const clear = () => {
      this.view++;
      this.current.set(null);
      this.status.set(false);
      this.error.set('');
      this.initialized.set(false);
    };
    const unregister = this.context.onDetach(clear);
    inject(DestroyRef).onDestroy(() => {
      unregister();
      clear();
    });
  }

  async open(scope: ShopScope, billId: string | null): Promise<void> {
    const view = ++this.view;
    this.current.set(null);
    this.error.set('');
    this.initialized.set(false);
    this.status.set(false);
    try {
      const row = billId ? await this.store.load(scope, voidTarget(billId)) : await this.pendingRecord(scope);
      if (!this.isCurrent(scope, view)) return;

      this.current.set(row);
      this.initialized.set(true);
    } catch {
      if (this.isCurrent(scope, view)) this.error.set('supplierBills.errors.storage');
    }
  }

  record(request: SupplierBillPreviewRequest): Promise<SupplierBillWriteResult | null> {
    return this.submit({ kind: 'record', request });
  }

  voidBill(billId: string, reason: string): Promise<SupplierBillWriteResult | null> {
    return this.submit({ kind: 'void', billId, reason });
  }

  private async submit(draft: BillWriteDraft): Promise<SupplierBillWriteResult | null> {
    return this.run(async (scope, view) => {
      if (this.current()?.pending) return null;
      const target = draft.kind === 'record' ? `${RECORD_PREFIX}${crypto.randomUUID()}` : voidTarget(draft.billId);
      const revision = draft.kind === 'record' ? 0 : this.current()?.revision ?? 0;
      const row = await this.store.prepare(scope, target, draft, revision);
      if (!this.isCurrent(scope, view)) return null;

      this.current.set(row);
      if (row.targetId !== target || row.pending?.status !== 'sending') {
        this.error.set('supplierBills.errors.pending');
        return null;
      }
      return this.send(scope, view, row, false);
    });
  }

  recover(action: RecoveryAction): Promise<SupplierBillWriteResult | null> {
    return this.run(async (scope, view) => {
      const row = this.current();
      if (!row?.pending) return null;
      const result = await firstValueFrom(this.api.check(scope, row.pending.payload));
      if (result) return this.confirm(scope, view, row, result);
      if (!this.isCurrent(scope, view)) return null;
      if (action === 'check') {
        this.error.set('supplierBills.errors.outcomeUnknown');
        return null;
      }

      const claimed = await this.store.claimRecovery(scope, row.targetId, row.pending.operationKey, row.pending.payload);
      if (!this.isCurrent(scope, view)) return null;
      this.current.set(claimed);
      return this.send(scope, view, claimed, true);
    });
  }

  private async run(
    command: (scope: ShopScope, view: number) => Promise<SupplierBillWriteResult | null>,
  ): Promise<SupplierBillWriteResult | null> {
    const scope = this.context.scope();
    const view = this.view;
    if (!scope?.shopId || !this.initialized() || this.busy()) return null;

    const mutation = this.context.beginMutation();
    this.status.set(true);
    this.error.set('');
    try {
      return await command(scope, view);
    } catch (failure) {
      if (this.isCurrent(scope, view)) this.showError(failure, 'supplierBills.errors.writeFailed');
      return null;
    } finally {
      mutation.release();
      if (this.isCurrent(scope, view)) this.status.set(false);
    }
  }

  private async send(scope: ShopScope, view: number, row: SavedBill, recovery: boolean): Promise<SupplierBillWriteResult | null> {
    const pending = row.pending;
    if (!pending) return null;
    let result: SupplierBillWriteResult;
    try {
      result = await firstValueFrom(this.api.send(scope, pending.payload));
    } catch (failure) {
      const settled = await this.store.settleFailure(scope, row.targetId, pending.operationKey, failure, recovery);
      if (this.isCurrent(scope, view)) {
        this.current.set(settled.record);
        this.showError(failure, settled.outcome === 'unknown' ? 'supplierBills.errors.pending' : 'supplierBills.errors.writeFailed');
      }
      return null;
    }
    return this.confirm(scope, view, row, result);
  }

  private async confirm(
    scope: ShopScope,
    view: number,
    row: SavedBill,
    result: SupplierBillWriteResult,
  ): Promise<SupplierBillWriteResult | null> {
    const key = row.pending?.operationKey;
    if (!key) return null;

    const settled = await this.store.settle(scope, row.targetId, key, 'confirmed', { response: result });
    if (settled?.confirmedOperationKey !== key && !(await this.store.isConfirmed(scope, row.targetId, key))) {
      throw new Error('Bill confirmation did not match the frozen operation.');
    }
    try {
      await this.store.clearConfirmed(scope, row.targetId, key);
    } catch {
      // The exact operation already has durable confirmation, so failed clean-up is safe.
    }
    if (!this.isCurrent(scope, view)) return null;
    this.current.set(null);
    return result;
  }

  private async pendingRecord(scope: ShopScope): Promise<SavedBill | null> {
    const rows = await this.store.list(scope);
    return rows.find((row) => row.draft.kind === 'record' && row.pending) ?? null;
  }

  private isCurrent(scope: ShopScope, view: number): boolean {
    return this.view === view && this.context.isCurrent(scope) && this.context.epoch() === scope.epoch;
  }

  private showError(failure: unknown, fallbackKey: string): void {
    this.error.set(this.errors.resolve(failure, { fallbackKey }).messageKey);
  }
}
