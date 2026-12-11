import { receiptBillEntry, type ReceivingCommand, type ReceivingCorrelation, receivingKey } from '../services/receiving.models';
import {
  OPERATING_ACCESS_ERROR_KEYS,
  OperatingAccessHintService,
  operatingAccessErrorKey,
} from '../../billing/status/operating-access-hint.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService, type LocalizedError } from '../../../core/i18n/api-error-message.service';
import { Store } from '@ngrx/store';
import { selectPurchaseOrdersState } from './purchase-orders.selectors';
import { inject, Injectable } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { Router } from '@angular/router';
import { catchError, map, of, switchMap, tap, mergeMap, from, EMPTY, firstValueFrom } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ScopeMismatchError } from '../../../core/context/scoped-request';
import { ReceivingDraftService } from '../services/receiving-draft.service';
import {
  normalizeReceivingErrors,
  receivingMessage,
  receivingProblem,
} from '../services/receiving-errors';

import type { ApiErrorPayload } from '../../../core/auth/auth.models';
import { DEFAULT_PURCHASE_ORDER_LIST_FILTERS, PurchaseOrderService } from '../services/purchase-order.service';
import { PurchaseOrdersActions } from './purchase-orders.actions';

@Injectable()
export class PurchaseOrdersEffects {
  private readonly apiErrors = inject(ApiErrorMessageService);
  private readonly actions$ = inject(Actions);
  private readonly service = inject(PurchaseOrderService);
  private readonly router = inject(Router);
  private readonly drafts = inject(ReceivingDraftService);
  private readonly context = inject(ShopContextService);
  private readonly access = inject(OperatingAccessHintService);
  private readonly state = inject(Store).selectSignal(selectPurchaseOrdersState);
  private readonly receivingInFlight = new Set<string>();

  readonly loadOrders$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.loadPurchaseOrdersRequested),
      switchMap(({ filters }) => {
        const scope = this.context.scope();
        return this.service
          .getPurchaseOrders({ ...DEFAULT_PURCHASE_ORDER_LIST_FILTERS, ...filters })
          .pipe(
            map((result) => PurchaseOrdersActions.loadPurchaseOrdersSucceeded({ result })),
            catchError((error) =>
              scope === this.context.scope()
                ? of(
                    PurchaseOrdersActions.loadPurchaseOrdersFailed(
                      this.accessFeedback(error, 'purchaseOrders.errors.unableToLoad', scope),
                    ),
                  )
                : EMPTY,
            ),
          );
      }),
    ),
  );

  readonly loadDetail$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.loadPurchaseOrderDetailRequested),
      switchMap(({ purchaseOrderId }) => {
        const scope = this.context.scope();
        return this.service.getPurchaseOrderDetail(purchaseOrderId).pipe(
          map((order) => PurchaseOrdersActions.loadPurchaseOrderDetailSucceeded({ order })),
          catchError((error) =>
            scope === this.context.scope()
              ? of(
                  PurchaseOrdersActions.loadPurchaseOrderDetailFailed(
                    this.accessFeedback(error, 'purchaseOrders.errors.unableToLoadDetail', scope),
                  ),
                )
              : EMPTY,
          ),
        );
      }),
    ),
  );

  readonly createDraft$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.createDraftRequested),
      switchMap(({ payload }) => {
        const scope = this.context.scope();
        return this.service.createDraft(payload).pipe(
          map((order) => PurchaseOrdersActions.createDraftSucceeded({ order })),
          catchError((error) =>
            scope === this.context.scope()
              ? of(
                  PurchaseOrdersActions.createDraftFailed(
                    this.accessFeedback(error, 'purchaseOrders.errors.unableToCreate', scope),
                  ),
                )
              : EMPTY,
          ),
        );
      }),
    ),
  );

  readonly updateDraft$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.updateDraftRequested),
      switchMap(({ purchaseOrderId, payload }) => {
        const scope = this.context.scope();
        return this.service.updateDraft(purchaseOrderId, payload).pipe(
          map((order) => PurchaseOrdersActions.updateDraftSucceeded({ order })),
          catchError((error) =>
            scope === this.context.scope()
              ? of(
                  PurchaseOrdersActions.updateDraftFailed(
                    this.accessFeedback(error, 'purchaseOrders.errors.unableToUpdate', scope),
                  ),
                )
              : EMPTY,
          ),
        );
      }),
    ),
  );

  readonly placeOrder$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.placeOrderRequested),
      switchMap(({ purchaseOrderId }) => {
        const scope = this.context.scope();
        return this.service.placePurchaseOrder(purchaseOrderId).pipe(
          map((order) => PurchaseOrdersActions.placeOrderSucceeded({ order })),
          catchError((error) =>
            scope === this.context.scope()
              ? of(
                  PurchaseOrdersActions.placeOrderFailed(
                    this.accessFeedback(error, 'purchaseOrders.errors.unableToPlace', scope),
                  ),
                )
              : EMPTY,
          ),
        );
      }),
    ),
  );

  readonly deleteDraft$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.deleteDraftRequested),
      switchMap(({ purchaseOrderId }) =>
        this.service.deleteDraft(purchaseOrderId).pipe(
          map(() => PurchaseOrdersActions.deleteDraftSucceeded({ purchaseOrderId })),
          catchError((error: { error?: ApiErrorPayload }) =>
            of(
              PurchaseOrdersActions.deleteDraftFailed({
                ...this.feedback(error, 'purchaseOrders.errors.unableToDelete'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly deleteDraftSucceeded$ = createEffect(
    () =>
      this.actions$.pipe(
        ofType(PurchaseOrdersActions.deleteDraftSucceeded),
        tap(() => {
          void this.router.navigate(['/inventory/purchase-orders']);
        }),
      ),
    { dispatch: false },
  );

  readonly cancelOrder$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.cancelOrderRequested),
      switchMap(({ purchaseOrderId, payload }) =>
        this.service.cancelPurchaseOrder(purchaseOrderId, payload).pipe(
          map((order) => PurchaseOrdersActions.cancelOrderSucceeded({ order })),
          catchError((error: { error?: ApiErrorPayload }) =>
            of(
              PurchaseOrdersActions.cancelOrderFailed({
                ...this.feedback(error, 'purchaseOrders.errors.unableToCancel'),
              }),
            ),
          ),
        ),
      ),
    ),
  );

  readonly receiveOrder$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.receiveOrderRequested),
      mergeMap((command) =>
        this.runReceiving(command.correlation, () => this.sendReceipt(command)),
      ),
    ),
  );

  readonly checkReceipt$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.checkReceiptRequested),
      mergeMap(({ correlation }) =>
        this.runReceiving(correlation, () => this.lookupReceipt(correlation)),
      ),
    ),
  );

  // A replay response is an issue-time snapshot. Refresh current views after durable confirmation.
  readonly receiptConfirmed$ = createEffect(() =>
    this.actions$.pipe(
      ofType(
        PurchaseOrdersActions.receiveOrderSucceeded,
        PurchaseOrdersActions.checkReceiptSucceeded,
      ),
      mergeMap(({ correlation }) => {
        if (!this.isCurrent(correlation)) return [];
        const state = this.state();
        const activeTarget = state.detailPurchaseOrderId ?? state.selectedOrder?.purchaseOrderId;
        return [
          ...(activeTarget === correlation.purchaseOrderId
            ? [
                PurchaseOrdersActions.loadPurchaseOrderDetailRequested({
                  purchaseOrderId: correlation.purchaseOrderId,
                }),
              ]
            : []),
          PurchaseOrdersActions.loadPurchaseOrdersRequested({ filters: state.filters }),
        ];
      }),
    ),
  );

  private runReceiving<T>(correlation: ReceivingCorrelation, work: () => Promise<T>) {
    const key = receivingKey(correlation);
    if (this.receivingInFlight.has(key)) return EMPTY;
    this.receivingInFlight.add(key);
    const mutation = this.context.beginMutation();
    return from(
      work().finally(() => {
        this.receivingInFlight.delete(key);
        mutation.release();
      }),
    ).pipe(mergeMap((result) => (this.isCurrent(correlation) ? of(result) : EMPTY)));
  }

  private isCurrent(correlation: ReceivingCorrelation): boolean {
    return (
      this.context.isCurrent(correlation.scope) && this.context.epoch() === correlation.scope.epoch
    );
  }

  // eslint-disable-next-line complexity -- Keep receipt submission and uncertainty recovery in the same sequence.
  private async sendReceipt(command: ReceivingCommand) {
    const { correlation, payload } = command;
    try {
      if (!this.isCurrent(correlation)) throw new ScopeMismatchError();
      const stored = command.recovery
        ? await this.drafts.claimRecovery(
            correlation.scope,
            correlation.purchaseOrderId,
            correlation.operationId,
            payload,
          )
        : await this.drafts.load(correlation.scope, correlation.purchaseOrderId);
      if (
        !stored?.pending ||
        stored.pending.operationId !== correlation.operationId ||
        JSON.stringify(stored.pending.payload) !== JSON.stringify(payload)
      )
        throw new ScopeMismatchError();
      if (!this.isCurrent(correlation)) throw new ScopeMismatchError();
      const order = await firstValueFrom(
        this.service.receivePurchaseOrder(
          correlation.purchaseOrderId,
          stored.pending.payload,
          correlation.scope,
        ),
      );
      if (!this.isCurrent(correlation)) throw new ScopeMismatchError();
      if (order.purchaseOrderId !== correlation.purchaseOrderId)
        throw new Error('Receipt target mismatch.');
      if (!(await this.confirmReceipt(correlation)))
        throw new Error('Receipt confirmation did not match durable work.');
      const billEntry = receiptBillEntry(order, stored.pending.payload);
      return PurchaseOrdersActions.receiveOrderSucceeded({ correlation, ...(billEntry ? { billEntry } : {}) });
    } catch (error) {
      let outcome: 'unknown' | 'rejected' = 'unknown';
      let storageFailed = false;
      try {
        const settled = await this.drafts.settleFailure(
          correlation.scope,
          correlation.purchaseOrderId,
          correlation.operationId,
          error,
          command.recovery,
        );
        if (
          settled.record?.confirmedOperationId === correlation.operationId ||
          (!settled.record &&
            (await this.drafts.isConfirmed(
              correlation.scope,
              correlation.purchaseOrderId,
              correlation.operationId,
            )))
        )
          return PurchaseOrdersActions.receiveOrderSucceeded({ correlation });
        outcome = settled.outcome;
      } catch {
        storageFailed = true;
      }
      const code = receivingProblem(error).code ?? receivingProblem(error).title ?? '';
      const licenceMessage = operatingAccessErrorKey(error);
      if (this.isCurrent(correlation)) this.access.reportRefusal(error, correlation.scope);
      const errorMessage = this.receiptFailureMessage(storageFailed, licenceMessage, outcome, code);
      return PurchaseOrdersActions.receiveOrderFailed({
        correlation,
        outcome,
        ...this.feedback(error, errorMessage, true),
        errorMessage,
        rowErrors: normalizeReceivingErrors(receivingProblem(error), payload),
      });
    }
  }

  private receiptFailureMessage(storageFailed: boolean, licenceMessage: string | null, outcome: string, code: string) {
    return storageFailed
      ? 'purchaseOrders.receiving.storageError'
      : (licenceMessage ??
        (outcome === 'unknown' && code !== 'Operation.PayloadMismatch'
          ? 'purchaseOrders.receiving.unknown'
          : receivingMessage(code)));
  }

  private async confirmReceipt(correlation: ReceivingCorrelation): Promise<boolean> {
    const record = await this.drafts.settle(
      correlation.scope,
      correlation.purchaseOrderId,
      correlation.operationId,
      'confirmed',
    );
    // An unmatched settlement is not proof. Only an exact tombstone, or its immutable archived
    // proof after cleanup, may acknowledge the operation; a replacement record is untouched.
    return (
      record?.confirmedOperationId === correlation.operationId ||
      (!record &&
        (await this.drafts.isConfirmed(
          correlation.scope,
          correlation.purchaseOrderId,
          correlation.operationId,
        )))
    );
  }

  // eslint-disable-next-line complexity -- Keep receipt identity checks around asynchronous lookup.
  private async lookupReceipt(correlation: ReceivingCorrelation) {
    try {
      const stored = await this.drafts.load(correlation.scope, correlation.purchaseOrderId);
      if (stored?.pending?.operationId !== correlation.operationId || !this.isCurrent(correlation))
        throw new ScopeMismatchError();
      const lookup = await firstValueFrom(
        this.service.getReceiptOperation(correlation.operationId, correlation.scope),
      );
      if (!this.isCurrent(correlation)) throw new ScopeMismatchError();
      if (
        lookup.operationKey !== correlation.operationId ||
        lookup.targetId !== correlation.purchaseOrderId ||
        lookup.response.purchaseOrderId !== correlation.purchaseOrderId ||
        lookup.operationType !== 'purchase-order-receipt'
      )
        throw new Error('Receipt lookup identity mismatch.');
      if (!(await this.confirmReceipt(correlation)))
        throw new Error('Receipt confirmation did not match durable work.');
      const billEntry = receiptBillEntry(lookup.response, stored.pending.payload);
      return PurchaseOrdersActions.checkReceiptSucceeded({ correlation, ...(billEntry ? { billEntry } : {}) });
    } catch (error) {
      try {
        await this.drafts.markUnknown(
          correlation.scope,
          correlation.purchaseOrderId,
          correlation.operationId,
        );
      } catch {
        /* Prepared remains frozen and recoverable. */
      }
      if (error instanceof HttpErrorResponse && error.status === 404)
        return PurchaseOrdersActions.checkReceiptMissing({ correlation });
      return PurchaseOrdersActions.checkReceiptFailed({
        correlation,
        ...this.accessFeedback(
          error,
          'purchaseOrders.receiving.lookupFailed',
          correlation.scope,
          true,
        ),
      });
    }
  }

  readonly closeOrder$ = createEffect(() =>
    this.actions$.pipe(
      ofType(PurchaseOrdersActions.closeOrderRequested),
      switchMap(({ purchaseOrderId, payload }) =>
        this.service.closePurchaseOrder(purchaseOrderId, payload).pipe(
          map((order) => PurchaseOrdersActions.closeOrderSucceeded({ order })),
          catchError((error: { error?: ApiErrorPayload }) =>
            of(
              PurchaseOrdersActions.closeOrderFailed({
                ...this.feedback(error, 'purchaseOrders.errors.unableToClose'),
              }),
            ),
          ),
        ),
      ),
    ),
  );
  private accessFeedback(
    error: unknown,
    fallback: string,
    scope: ShopScope | null,
    preserveFallback = false,
  ) {
    this.access.reportRefusal(error, scope);
    const message = operatingAccessErrorKey(error);
    return this.feedback(error, message ?? fallback, !!message || preserveFallback);
  }

  private feedback(
    error: unknown,
    fallbackKey: string,
    preserveKey = false,
  ): { errorMessage: string; localizedError?: LocalizedError } {
    const resolved = this.apiErrors.resolve(error, {
      fallbackKey,
      codeMap: PURCHASE_ORDER_ERROR_KEYS,
      fieldMap: {
        SupplierId: 'supplierName',
        SupplierName: 'supplierName',
        SupplierReference: 'supplierReferenceNumber',
        SupplierReferenceNumber: 'supplierReferenceNumber',
        ExpectedDeliveryDate: 'expectedDeliveryDate',
      },
    });
    const localizedError = preserveKey ? { ...resolved, messageKey: fallbackKey } : resolved;
    return {
      errorMessage: localizedError.messageKey,
      ...(localizedError.correlationId || localizedError.fieldErrors.length
        ? { localizedError }
        : {}),
    };
  }
}

const PURCHASE_ORDER_ERROR_KEYS: Readonly<Record<string, string>> = {
  ...OPERATING_ACCESS_ERROR_KEYS,
  'PurchaseOrder.NotFound': 'purchaseOrders.errors.notFound',
  'PurchaseOrder.UserCannotCreatePurchaseOrder': 'purchaseOrders.errors.forbidden',
  'PurchaseOrder.InvalidLineQuantity': 'purchaseOrders.errors.invalidLineQuantity',
  'PurchaseOrder.InvalidLineUnitCost': 'purchaseOrders.errors.invalidLineUnitCost',
  'PurchaseOrder.LineDescriptionRequired': 'purchaseOrders.errors.lineDescriptionRequired',
  'PurchaseOrder.DuplicateItem': 'purchaseOrders.errors.duplicateItem',
  'PurchaseOrder.CannotUpdateNonDraft': 'purchaseOrders.errors.cannotUpdateNonDraft',
  'PurchaseOrder.UserCannotMutatePurchaseOrder': 'purchaseOrders.errors.forbidden',
  'PurchaseOrder.SupplierRequired': 'purchaseOrders.errors.supplierRequired',
  'PurchaseOrder.SupplierInvalidForPlacement': 'purchaseOrders.errors.supplierInvalidForPlacement',
  'PurchaseOrder.AtLeastOneLineRequired': 'purchaseOrders.errors.atLeastOneLineRequired',
  'PurchaseOrder.CannotPlaceNonDraft': 'purchaseOrders.errors.cannotPlaceNonDraft',
  'PurchaseOrder.CannotDeleteNonDraft': 'purchaseOrders.errors.cannotDeleteNonDraft',
  'PurchaseOrder.CannotCancelAfterReceipt': 'purchaseOrders.errors.cannotCancelAfterReceipt',
  'PurchaseOrder.CannotCancelInvalidStatus': 'purchaseOrders.errors.cannotCancelInvalidStatus',
  'PurchaseOrder.CancellationReasonRequired': 'purchaseOrders.errors.cancellationReasonRequired',
  'PurchaseOrder.CannotCloseInvalidStatus': 'purchaseOrders.errors.cannotCloseInvalidStatus',
  'PurchaseOrder.CloseReasonRequired': 'purchaseOrders.errors.closeReasonRequired',
};
