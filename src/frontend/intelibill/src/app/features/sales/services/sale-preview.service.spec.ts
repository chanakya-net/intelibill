import type { DestroyRef } from '@angular/core';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { of, Subject } from 'rxjs';

import { NetworkStatusService } from '../../../core/services/network-status.service';
import type { CartItem } from './sale-cart-state.service';
import { SaleCartStateService } from './sale-cart-state.service';
import type { SalePreviewDto } from './sale.models';
import { SaleService } from './sale.service';
import { SalePreviewService } from './sale-preview.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SalePreviewService', () => {
  const canReachApi = signal(true);
  const saleService = {
    previewSale: vi.fn<SaleService['previewSale']>(),
  };
  const networkStatus = {
    canReachApi,
  };
  const cartState = {
    resetHsnCodes: vi.fn<SaleCartStateService['resetHsnCodes']>(),
  };

  class TestDestroyRef implements DestroyRef {
    private callbacks: Array<() => void> = [];
    private destroyedFlag = false;

    get destroyed(): boolean {
      return this.destroyedFlag;
    }

    onDestroy(callback: () => void): () => void {
      if (this.destroyedFlag) {
        callback();
        return () => undefined;
      }
      this.callbacks.push(callback);
      return () => {
        this.callbacks = this.callbacks.filter((entry) => entry !== callback);
      };
    }

    destroy(): void {
      if (this.destroyedFlag) {
        return;
      }
      this.destroyedFlag = true;
      this.callbacks.forEach((callback) => callback());
      this.callbacks = [];
    }
  }

  function setup(): SalePreviewService {
    TestBed.configureTestingModule({
      providers: [
        SalePreviewService,
        { provide: SaleService, useValue: saleService },
        { provide: NetworkStatusService, useValue: networkStatus },
        { provide: SaleCartStateService, useValue: cartState },
      ],
    });

    return TestBed.inject(SalePreviewService);
  }

  beforeEach(() => {
    TestBed.resetTestingModule();
    canReachApi.set(true);
    saleService.previewSale.mockReturnValue(of(makePreview()));
    vi.clearAllMocks();
  });

  it('invalidates an unsubmitted preview immediately when the cart requests a refresh', () => {
    const service = setup();
    service.checkoutPreview.set(makePreview());
    service.triggerPreview();
    expect(service.checkoutPreview()).toBeNull();
  });

  it('rejects an old asynchronous response arriving inside the next cart debounce window', async () => {
    vi.useFakeTimers();
    const service = setup();
    const destroyRef = new TestDestroyRef();
    const oldResponse = new Subject<SalePreviewDto>();
    const applied = vi.fn();
    const nextPreview = { ...makePreview(), totalAmount: 200 };
    saleService.previewSale.mockReturnValueOnce(oldResponse).mockReturnValueOnce(of(nextPreview));
    try {
      service.refreshOnlinePreview({
        destroyRef,
        getCart: () => [makeCartItem()],
        getSaleDiscount: () => ({ type: 0, value: 0 }),
        onPreviewApplied: applied
      });
      service.triggerPreview();
      await vi.advanceTimersByTimeAsync(300);
      expect(saleService.previewSale).toHaveBeenCalledTimes(1);
      service.triggerPreview();
      await vi.advanceTimersByTimeAsync(100);
      oldResponse.next(makePreview());
      oldResponse.complete();
      await Promise.resolve();
      expect(service.checkoutPreview()).toBeNull();
      expect(service.isPreviewLoading()).toBe(true);
      expect(applied).not.toHaveBeenCalled();
      await vi.advanceTimersByTimeAsync(200);
      expect(service.checkoutPreview()).toEqual(nextPreview);
      expect(applied).toHaveBeenCalledTimes(1);
    } finally {
      destroyRef.destroy();
      saleService.previewSale.mockReset();
      vi.useRealTimers();
    }
  });

  it('debounces preview trigger before calling the API', async () => {
    vi.useFakeTimers();
    const service = setup();
    const destroyRef = new TestDestroyRef();

    service.refreshOnlinePreview({
      destroyRef,
      getCart: () => [makeCartItem()],
      getSaleDiscount: () => ({ type: 0, value: 0 }),
    });

    service.triggerPreview();
    expect(saleService.previewSale).not.toHaveBeenCalled();

    vi.advanceTimersByTime(299);
    expect(saleService.previewSale).not.toHaveBeenCalled();

    vi.advanceTimersByTime(1);
    await Promise.resolve();

    expect(saleService.previewSale).toHaveBeenCalledTimes(1);
    expect(service.checkoutPreview()).toEqual(makePreview());
    vi.useRealTimers();
  });

  it('refreshes immediately on server update trigger', async () => {
    const service = setup();
    const destroyRef = new TestDestroyRef();

    service.refreshOnServerUpdate({
      destroyRef,
      getCart: () => [makeCartItem()],
      getSaleDiscount: () => ({ type: 0, value: 0 }),
    });

    service.triggerServerUpdateRefresh();
    await Promise.resolve();

    expect(saleService.previewSale).toHaveBeenCalledTimes(1);
  });

  it('rebinds preview callbacks when page is recreated', async () => {
    vi.useFakeTimers();
    const service = setup();
    const firstDestroyRef = new TestDestroyRef();
    const secondDestroyRef = new TestDestroyRef();
    const appliedFirst = vi.fn();
    const appliedSecond = vi.fn();

    service.refreshOnlinePreview({
      destroyRef: firstDestroyRef,
      getCart: () => [makeCartItem()],
      getSaleDiscount: () => ({ type: 0, value: 0 }),
      onPreviewApplied: appliedFirst,
    });

    service.triggerPreview();
    vi.advanceTimersByTime(300);
    await Promise.resolve();
    expect(appliedFirst).toHaveBeenCalledTimes(1);

    firstDestroyRef.destroy();

    service.refreshOnlinePreview({
      destroyRef: secondDestroyRef,
      getCart: () => [makeCartItem()],
      getSaleDiscount: () => ({ type: 0, value: 0 }),
      onPreviewApplied: appliedSecond,
    });

    service.triggerPreview();
    vi.advanceTimersByTime(300);
    await Promise.resolve();

    expect(appliedFirst).toHaveBeenCalledTimes(1);
    expect(appliedSecond).toHaveBeenCalledTimes(1);
    expect(saleService.previewSale).toHaveBeenCalledTimes(2);
    vi.useRealTimers();
  });

  it('tracks preview request lifecycle and ignores stale responses', () => {
    const service = setup();

    const firstRequest = service.beginPreviewRequest();
    const secondRequest = service.beginPreviewRequest();

    service.finishPreviewRequest(firstRequest, makePreview());
    expect(service.checkoutPreview()).toBeNull();

    service.finishPreviewRequest(secondRequest, makePreview());
    expect(service.checkoutPreview()).toEqual(makePreview());
    expect(service.isPreviewLoading()).toBe(false);
  });

  it('stores preview errors when requests fail', () => {
    const service = setup();
    const requestId = service.beginPreviewRequest();

    service.finishPreviewRequest(requestId, null, { failed: true, errorMessage: 'Preview failed.' });

    expect(service.previewError()).toBe('Preview failed.');
    expect(service.checkoutPreview()).toBeNull();
  });

  it('marks preview invalid and ignores stale responses', () => {
    const service = setup();
    const requestId = service.beginPreviewRequest();

    service.markPreviewInvalid('sales.newSale.overrides.invalid');
    service.finishPreviewRequest(requestId, makePreview());

    expect(service.checkoutPreview()).toBeNull();
    expect(service.isPreviewLoading()).toBe(false);
    expect(service.previewError()).toBe('sales.newSale.overrides.invalid');
  });

  it('clears preview errors without mutating the component state directly', () => {
    const service = setup();

    service.markPreviewInvalid('sales.newSale.overrides.invalid');
    service.clearPreviewError();

    expect(service.previewError()).toBe('');
    expect(service.checkoutPreview()).toBeNull();
  });

  it('extracts preview error details from backend payloads', () => {
    const service = setup();
    const detailError = { error: { detail: 'Pricing invalid.' } };
    const fallbackError = { error: { title: 'Oops' } };

    expect(service.extractPreviewErrorMessage(detailError)).toBe('Pricing invalid.');
    expect(service.extractPreviewErrorMessage(fallbackError)).toBe('Oops');
    expect(service.extractPreviewErrorMessage({})).toBe('sales.newSale.previewError');
  });

  it('explains a quantity the server refuses for its unit, whichever way the code arrives', () => {
    const service = setup();
    const handlerError = { error: { title: 'Sale.QuantityPrecisionExceeded', detail: "Quantity for 'X' is sold in PCS." } };
    const validatorError = {
      error: { title: 'Validation.Failed', errors: [{ code: 'Sale.QuantityPrecisionExceeded', description: 'English' }] },
    };

    expect(service.extractPreviewErrorMessage(handlerError)).toBe('sales.newSale.quantityPrecisionExceeded');
    expect(service.extractPreviewErrorMessage(validatorError)).toBe('sales.newSale.quantityPrecisionExceeded');
  });

  it('resets the HSN of the lines a Sale.HsnCodeMismatch refusal names', () => {
    const service = setup();
    const refusal = {
      error: {
        code: 'Sale.HsnCodeMismatch',
        affectedItems: [{ lineNumber: 2, itemName: 'Tea', barcode: 'BC-2' }],
      },
    };

    expect(service.extractPreviewErrorMessage(refusal)).toBe('errors.sale.hsnCodeMismatch');
    expect(cartState.resetHsnCodes).toHaveBeenCalledWith([{ lineNumber: 2, itemName: 'Tea', barcode: 'BC-2' }]);
  });

  function makePreview(): SalePreviewDto {
    return {
      totalAmount: 100,
      totalTaxableAmount: 100,
      totalTaxAmount: 0,
      totalDiscountAmount: 0,
      saleLevelEligibleSubtotal: 100,
      configuredSaleRule: null,
      lines: [],
      infos: [],
      warnings: [],
    };
  }

  function makeCartItem(): CartItem {
    return {
      clientLineKey: 'line-1',
      barcode: 'BC-1',
      itemName: 'Item',
      batchNumber: 'B-1',
      inventoryBatchId: 'batch-1',
      quantity: 1,
      availableQuantity: 5,
      salesPrice: 100,
      mrp: 100,
      taxRatePercent: 18,
      taxIncluded: true,
      costPrice: 50,
      itemDiscountType: 0,
      itemDiscountValue: 0,
      hsnCode: null,
      uom: 'PCS',
      quantityScale: 0,
      documentUnit: 'NOS',
    };
  }
});
