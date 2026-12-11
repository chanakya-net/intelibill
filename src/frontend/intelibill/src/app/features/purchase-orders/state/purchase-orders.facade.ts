import {
  selectLocalizedError,
  selectAllPurchaseOrders,
  selectReceivingOperations,
  selectCreateDraftSucceeded,
  selectPurchaseOrdersErrorMessage,
  selectPurchaseOrdersFilters,
  selectPurchaseOrdersLoadingDetail,
  selectPurchaseOrdersLoadingList,
  selectPurchaseOrdersPagination,
  selectPurchaseOrdersSubmitting,
  selectSelectedPurchaseOrder,
} from './purchase-orders.selectors';
import { type Signal, Injectable, computed, inject } from '@angular/core';
import { Store } from '@ngrx/store';

import {
  type CancelPurchaseOrderRequest,
  type ClosePurchaseOrderRequest,
  type CreatePurchaseOrderDraftRequest,
  type PurchaseOrderDetail,
  type PurchaseOrderListFilters,
  type PurchaseOrderListItem,
  DEFAULT_PURCHASE_ORDER_LIST_FILTERS,
} from '../services/purchase-order.service';
import {
  type ReceivingCommand,
  type ReceivingCorrelation,
  type ReceivingOperationState,
  receivingKey,
} from '../services/receiving.models';
import { PurchaseOrdersActions } from './purchase-orders.actions';

@Injectable({ providedIn: 'root' })
export class PurchaseOrdersFacade {
  private readonly store = inject(Store);
  readonly localizedError = this.store.selectSignal(selectLocalizedError);

  readonly receivingOperations = this.store.selectSignal(selectReceivingOperations);
  readonly lastReceiptBillEntry = computed(() => {
    const newest = Object.values(this.receivingOperations()).reverse().find((entry) => entry.status === 'confirmed');
    return newest?.billEntry ?? null;
  });

  receivingState(correlation: ReceivingCorrelation): ReceivingOperationState | null {
    return this.receivingOperations()[receivingKey(correlation)] ?? null;
  }

  readonly orders: Signal<readonly PurchaseOrderListItem[]> =
    this.store.selectSignal(selectAllPurchaseOrders);
  readonly isLoadingList: Signal<boolean> = this.store.selectSignal(
    selectPurchaseOrdersLoadingList,
  );
  readonly isLoadingDetail: Signal<boolean> = this.store.selectSignal(
    selectPurchaseOrdersLoadingDetail,
  );
  readonly isSubmitting: Signal<boolean> = this.store.selectSignal(selectPurchaseOrdersSubmitting);
  readonly errorMessage: Signal<string> = this.store.selectSignal(selectPurchaseOrdersErrorMessage);
  readonly selectedOrder: Signal<PurchaseOrderDetail | null> = this.store.selectSignal(
    selectSelectedPurchaseOrder,
  );
  readonly createSucceeded: Signal<boolean> = this.store.selectSignal(selectCreateDraftSucceeded);
  readonly filters: Signal<PurchaseOrderListFilters> = this.store.selectSignal(
    selectPurchaseOrdersFilters,
  );
  readonly pagination: Signal<{ totalCount: number; pageNumber: number; pageSize: number }> =
    this.store.selectSignal(selectPurchaseOrdersPagination);

  loadOrders(filters: Partial<PurchaseOrderListFilters> = {}): void {
    this.store.dispatch(
      PurchaseOrdersActions.loadPurchaseOrdersRequested({
        filters: { ...DEFAULT_PURCHASE_ORDER_LIST_FILTERS, ...this.filters(), ...filters },
      }),
    );
  }

  loadDetail(purchaseOrderId: string): void {
    this.store.dispatch(
      PurchaseOrdersActions.loadPurchaseOrderDetailRequested({ purchaseOrderId }),
    );
  }

  createDraft(payload: CreatePurchaseOrderDraftRequest): void {
    this.store.dispatch(PurchaseOrdersActions.createDraftRequested({ payload }));
  }

  updateDraft(purchaseOrderId: string, payload: CreatePurchaseOrderDraftRequest): void {
    this.store.dispatch(PurchaseOrdersActions.updateDraftRequested({ purchaseOrderId, payload }));
  }

  placeOrder(purchaseOrderId: string): void {
    this.store.dispatch(PurchaseOrdersActions.placeOrderRequested({ purchaseOrderId }));
  }

  deleteDraft(purchaseOrderId: string): void {
    this.store.dispatch(PurchaseOrdersActions.deleteDraftRequested({ purchaseOrderId }));
  }

  cancelOrder(purchaseOrderId: string, payload: CancelPurchaseOrderRequest): void {
    this.store.dispatch(PurchaseOrdersActions.cancelOrderRequested({ purchaseOrderId, payload }));
  }

  closeOrder(purchaseOrderId: string, payload: ClosePurchaseOrderRequest): void {
    this.store.dispatch(PurchaseOrdersActions.closeOrderRequested({ purchaseOrderId, payload }));
  }

  receiveOrder(purchaseOrderId: string, command: ReceivingCommand): void {
    if (command.correlation.purchaseOrderId !== purchaseOrderId) return;
    this.store.dispatch(PurchaseOrdersActions.receiveOrderRequested(command));
  }

  checkReceipt(correlation: ReceivingCorrelation): void {
    this.store.dispatch(PurchaseOrdersActions.checkReceiptRequested({ correlation }));
  }

  clearDetail(): void {
    this.store.dispatch(PurchaseOrdersActions.clearDetail());
  }

  clearError(): void {
    this.store.dispatch(PurchaseOrdersActions.clearError());
  }

  resetListFilters(): void {
    this.store.dispatch(PurchaseOrdersActions.resetListFilters());
  }
}
