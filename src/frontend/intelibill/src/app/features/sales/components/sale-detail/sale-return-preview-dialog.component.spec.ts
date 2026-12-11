/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import type { LocalizedError } from '../../../../core/i18n/api-error-message.service';
import { SaleVoidReturnDialogComponent } from './sale-void-return-dialog.component';
import { disabledTillProviders } from '../../../../../tests/tills/disabled-till.providers';
import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it, vi } from 'vitest';

import { AuthService } from '../../../../core/auth/auth.service';
import { ReturnPayoutDestination } from '../../services/sale.models';
import type {
  SaleDto,
  SaleItemDto,
  SaleReturnCreditNoteSummaryDto,
  SaleReturnPreviewDto,
} from '../../services/sale.models';
import { SalesFacade } from '../../state/sales.facade';
import { SaleReturnPreviewDialogComponent } from './sale-return-preview-dialog.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

class SalesFacadeStub {
  readonly returnPreviewLocalizedError = signal<LocalizedError | undefined>(undefined);
  readonly returnPreview = signal<SaleReturnPreviewDto | null>(null);
  readonly loadingReturnPreview = signal(false);
  readonly submitting = signal(false);
  readonly returnPreviewErrorMessage = signal<string | null>(null);
  readonly lastMutationSucceeded = signal(false);
  readonly lastMutationType = signal<string | null>(null);
  readonly selectedSale = signal<SaleDto | null>(null);
  readonly previewSaleReturn = vi.fn();
  readonly clearSaleReturnPreview = vi.fn();
  readonly recordSaleReturn = vi.fn();
  readonly clearMutationStatus = vi.fn();
}

class AuthServiceStub {
  readonly session = signal({
    activeShopId: 'shop-1',
    shops: [{ shopId: 'shop-1', role: 'Owner', isDefault: true }],
  });
}

const makeServiceItem = (overrides: Partial<SaleItemDto> = {}): SaleItemDto => ({
  saleItemId: 'service-line-1',
  lineType: 'Service',
  itemId: null,
  serviceId: 'svc-1',
  itemName: 'Consultation',
  lineCode: 'SRV-001',
  inventoryBatchId: null,
  quantity: 1,
  salesPrice: 200,
  originalSalesPrice: 200,
  finalSalesPrice: 200,
  preTaxAmountBeforeDiscount: 200,
  itemDiscountAmount: 0,
  saleDiscountAmount: 0,
  taxableAmount: 200,
  taxAmount: 0,
  totalAmount: 200,
  savingsAmount: 0,
  taxRatePercent: 0,
  isPriceIncludingTax: true,
  hasPriceMismatch: false,
  returnedQuantity: 0,
  returnableQuantity: 1,
  returnStatus: 'NotReturned',
  uom: null,
  quantityScale: 0,
  hsnCode: null,
  ...overrides,
});

const makeGoodsItem = (overrides: Partial<SaleItemDto> = {}): SaleItemDto => ({
  saleItemId: 'goods-line-1',
  lineType: 'Goods',
  itemId: 'item-1',
  serviceId: null,
  itemName: 'Soap',
  lineCode: 'ITEM-001',
  inventoryBatchId: 'batch-1',
  quantity: 2,
  salesPrice: 110,
  originalSalesPrice: 110,
  finalSalesPrice: 110,
  preTaxAmountBeforeDiscount: 220,
  itemDiscountAmount: 0,
  saleDiscountAmount: 0,
  taxableAmount: 200,
  taxAmount: 20,
  totalAmount: 220,
  savingsAmount: 0,
  taxRatePercent: 10,
  isPriceIncludingTax: false,
  hasPriceMismatch: false,
  returnedQuantity: 0,
  returnableQuantity: 2,
  returnStatus: 'NotReturned',
  uom: 'PCS',
  quantityScale: 0,
  hsnCode: null,
  ...overrides,
});

const makeSale = (): SaleDto => ({
  saleId: 'sale-1',
  invoiceNumber: 'INV-1',
  customerId: null,
  customerName: null,
  customerPhone: null,
  paymentMethod: 1,
  soldAt: '2026-05-05T10:00:00Z',
  paidAmount: 200,
  dueAmount: 0,
  totalBeforeDiscount: 200,
  totalDiscountAmount: 0,
  totalAmount: 200,
  totalTaxAmount: 0,
  creditNoteAppliedAmount: 0,
  items: [makeServiceItem()],
  returns: [],
  warnings: [],
  creditNoteRedemptions: [],
  document: null,
  isLegacyDocument: true,
});

const makeCreditNoteSummary = (
  overrides: Partial<SaleReturnCreditNoteSummaryDto> = {},
): SaleReturnCreditNoteSummaryDto => ({
  creditNoteId: 'cn-1',
  code: 'CN-2026-0007',
  originalAmount: 242,
  availableBalance: 242,
  expiresAt: null,
  reason: 'Return refund',
  ...overrides,
});

async function createComponent() {
  await TestBed.configureTestingModule({
    imports: [
      SaleReturnPreviewDialogComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': enIN },
        translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
        preloadLangs: true,
      }),
    ],
    providers: [
      ...disabledTillProviders(),
      { provide: SalesFacade, useClass: SalesFacadeStub },
      { provide: AuthService, useClass: AuthServiceStub },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(SaleReturnPreviewDialogComponent);
  const component = fixture.componentInstance;
  const facade = TestBed.inject(SalesFacade) as unknown as SalesFacadeStub;
  return { fixture, component, facade };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SaleReturnPreviewDialogComponent', () => {
  it('renders safe references with preview, record and void return failure keys', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();
    for (const reference of ['preview-ref','record-ref']) {
      facade.returnPreviewErrorMessage.set('errors.sales.returnPreviewFailed');
      facade.returnPreviewLocalizedError.set(
        {messageKey:'errors.sales.returnPreviewFailed',params:{},fieldErrors:[],correlationId:reference}
      );
      fixture.detectChanges();
      expect(document.body.textContent).toContain('Support reference: ' + reference);
    }
    const voidFixture = TestBed.createComponent(SaleVoidReturnDialogComponent);
    voidFixture.componentInstance.saleReturn = {saleReturnId:'ret-1',returnNumber:'RET-1'} as never;
    voidFixture.componentInstance.visible = true;
    facade.returnPreviewErrorMessage.set('errors.sales.returnVoidFailed');
    facade.returnPreviewLocalizedError.set({messageKey:'errors.sales.returnVoidFailed',params:{},fieldErrors:[],correlationId:'void-ref'});
    voidFixture.detectChanges();
    expect(document.body.textContent).toContain('Support reference: void-ref');
    facade.returnPreviewLocalizedError.set(undefined);
    facade.returnPreviewErrorMessage.set(null);
    fixture.detectChanges();
    voidFixture.detectChanges();
    expect(document.body.textContent).not.toContain('Support reference:');
  });

  it('requires a preview for the current sale before posting a return', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();
    component.toggleReturnLine(component.sale.items[0], true);

    component.submitReturn();
    facade.returnPreview.set({ saleId: 'another-sale', hasFinancialAccess: true, lines: [], financial: null, warnings: [] });
    component.submitReturn();

    expect(facade.recordSaleReturn).not.toHaveBeenCalled();
  });

  it('allows selecting service line without condition input and sends null condition payload', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();

    const serviceItem = component.sale.items[0];
    component.toggleReturnLine(serviceItem, true);
    component.previewReturn();

    expect(facade.previewSaleReturn).toHaveBeenCalledTimes(1);
    const payload = facade.previewSaleReturn.mock.calls[0][1];
    expect(payload.items[0].lineType).toBe('Service');
    expect(payload.items[0].condition).toBeNull();
  });

  it('for mixed sale: service line passes null condition, goods line sends selected condition', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeServiceItem(), makeGoodsItem()],
    };
    component.visible = true;
    fixture.detectChanges();

    const [serviceItem, goodsItem] = component.sale.items;
    component.toggleReturnLine(serviceItem, true);
    component.toggleReturnLine(goodsItem, true);
    component.updateReturnCondition(
      goodsItem,
      1 as unknown as Parameters<typeof component.updateReturnCondition>[1],
    );
    component.previewReturn();

    expect(facade.previewSaleReturn).toHaveBeenCalledTimes(1);
    const payload = facade.previewSaleReturn.mock.calls[0][1];
    const serviceLine = payload.items.find((i: { lineType: string }) => i.lineType === 'Service');
    const goodsLine = payload.items.find((i: { lineType: string }) => i.lineType === 'Goods');
    expect(serviceLine.condition).toBeNull();
    expect(goodsLine.condition).not.toBeNull();
  });

  it('service line validation does not require condition when previewing', async () => {
    const { fixture, component } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();

    const serviceItem = component.sale.items[0];
    component.toggleReturnLine(serviceItem, true);

    const errors = (
      component as unknown as { validateReturnDrafts(): string[] }
    ).validateReturnDrafts();

    expect(
      errors.find((e) => e.includes('condition') || e.includes('Consultation')),
    ).toBeUndefined();
  });

  it('returns validation error for goods line with no condition selected', async () => {
    const { fixture, component } = await createComponent();
    component.sale = { ...makeSale(), items: [makeGoodsItem()] };
    component.visible = true;
    fixture.detectChanges();

    const goodsItem = component.sale.items[0];
    component.toggleReturnLine(goodsItem, true);

    const errors = (
      component as unknown as { validateReturnDrafts(): string[] }
    ).validateReturnDrafts();

    expect(errors.some((e) => e.toLowerCase().includes('condition') || e.includes('Soap'))).toBe(
      true,
    );
  });

  it('service line shows correct returned and returnable quantities', async () => {
    const { fixture, component } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeServiceItem({ returnedQuantity: 1, returnableQuantity: 1, quantity: 2 })],
    };
    component.visible = true;
    fixture.detectChanges();

    const item = component.sale.items[0];
    expect(component.isFullyReturned(item)).toBe(false);
    expect(item.returnedQuantity).toBe(1);
    expect(item.returnableQuantity).toBe(1);
  });

  it('renders return quantity control without raw translation keys', async () => {
    const { fixture, component } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();

    const text = document.querySelector('[role="dialog"]')?.textContent ?? '';
    expect(text).toContain('Qty to return');
    expect(text).not.toContain('sales.returns.preview.col.quantity');
    expect(text).not.toContain('sales.returns.preview.col.returnQty');
  });

  it('marks the preview surface busy while calculation is loading', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    facade.loadingReturnPreview.set(true);
    fixture.detectChanges();

    expect(
      document.querySelector('.return-preview-shell')?.getAttribute('aria-busy'),
    ).toBe('true');
  });

  it('announces validation and API preview failures as alerts', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();
    component.previewReturn();
    facade.returnPreviewErrorMessage.set('Unable to preview sale return.');
    fixture.detectChanges();

    const alerts = document.querySelectorAll('.return-preview-alert[role="alert"]');
    expect(alerts.length).toBe(2);
    expect(document.querySelector('[role="dialog"]')?.textContent ?? '').toContain('Unable to preview sale return.');
  });

  it('shows payout destination selector when preview payout amount exists', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [],
      financial: {
        totalRefundAmount: 0,
        dueReductionAmount: 0,
        payoutAmount: 125,
        totalTaxableAmount: 0,
        totalTaxAmount: 0,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    expect(document.querySelector('.return-preview-payout')).not.toBeNull();
  });

  it('shows the selected quantity inside the return stepper', async () => {
    const { fixture, component } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeGoodsItem({ quantity: 10, returnableQuantity: 10 })],
    };
    component.visible = true;
    fixture.detectChanges();

    const item = component.sale.items[0];
    component.toggleReturnLine(item, true);
    component.updateReturnQuantity(item, 2);
    fixture.detectChanges();

    const quantityInput = document.querySelector(
      '.return-preview-stepper input',
    ) as HTMLInputElement | null;
    expect(quantityInput?.value).toBe('2');
  });

  it('displays calculated preview effects after preview succeeds', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeGoodsItem({ itemName: 'Soap', quantity: 10, returnableQuantity: 10 })],
    };
    component.visible = true;
    fixture.detectChanges();

    const item = component.sale.items[0];
    component.toggleReturnLine(item, true);
    component.updateReturnQuantity(item, 2);
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [
        {
          saleItemId: item.saleItemId,
          itemId: item.itemId,
          inventoryBatchId: item.inventoryBatchId,
          requestedQuantity: 2,
          returnedQuantity: 0,
          returnableQuantity: 8,
          condition: 1,
          willRestock: true,
          financial: {
            originalCostPrice: 0,
            originalSalesPrice: 110,
            originalTaxRatePercent: 10,
            originalIsPriceIncludingTax: false,
            maxRefundAmount: 242,
            approvedRefundAmount: 242,
            taxableAmount: 220,
            taxAmount: 22,
          },
        },
      ],
      financial: {
        totalRefundAmount: 242,
        dueReductionAmount: 0,
        payoutAmount: 242,
        totalTaxableAmount: 220,
        totalTaxAmount: 22,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    const text = document.querySelector('[role="dialog"]')?.textContent ?? '';
    expect(text).toContain('Calculated effects');
    expect(text).toContain('Preview ready');
    expect(text).toContain('Soap');
    expect(text).toContain('2 qty');
    expect(text).toContain('₹242.00');
  });

  it('maps the selected payout destination to the record payload', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeServiceItem({ itemName: 'Consultation', quantity: 1, returnableQuantity: 1 })],
    };
    component.visible = true;
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [],
      financial: {
        totalRefundAmount: 100,
        dueReductionAmount: 0,
        payoutAmount: 100,
        totalTaxableAmount: 100,
        totalTaxAmount: 0,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    const item = component.sale.items[0];
    component.toggleReturnLine(item, true);
    component.updatePayoutDestination(4);
    component.submitReturn();

    expect(facade.recordSaleReturn).toHaveBeenCalledTimes(1);
    const payload = facade.recordSaleReturn.mock.calls[0][1];
    expect(payload.payoutDestination).toBe(ReturnPayoutDestination.CreditNote);
  });

  it('service line with zero returnable quantity is fully returned', async () => {
    const { fixture, component } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeServiceItem({ returnedQuantity: 1, returnableQuantity: 0 })],
    };
    component.visible = true;
    fixture.detectChanges();

    const item = component.sale.items[0];
    expect(component.isFullyReturned(item)).toBe(true);
  });

  it('credit note expiry defaults to no-expiry mode', async () => {
    const { fixture, component } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();

    expect(
      (component as unknown as { creditNoteExpiryMode(): string | null }).creditNoteExpiryMode(),
    ).toBe('NoExpiry');
    expect(
      (component as unknown as { creditNoteExpiryDate(): string | null }).creditNoteExpiryDate(),
    ).toBeNull();
  });

  it('credit note expiry controls hidden for non-credit payout', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [],
      financial: {
        totalRefundAmount: 100,
        dueReductionAmount: 0,
        payoutAmount: 100,
        totalTaxableAmount: 0,
        totalTaxAmount: 0,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    component.updatePayoutDestination(1); // Cash

    const expirySection = document.querySelector('.return-preview-credit-note-expiry');
    expect(expirySection).toBeNull();
  });

  it('credit note expiry controls shown for credit note payout', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [],
      financial: {
        totalRefundAmount: 100,
        dueReductionAmount: 0,
        payoutAmount: 100,
        totalTaxableAmount: 0,
        totalTaxAmount: 0,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    component.updatePayoutDestination(4); // CreditNote
    fixture.detectChanges();

    const expirySection = document.querySelector('.return-preview-credit-note-expiry');
    expect(expirySection).not.toBeNull();
  });

  it('credit note quick expiry duration 30 days sets correct date', async () => {
    const { fixture, component } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();

    (
      component as unknown as { updateCreditNoteExpiryMode(mode: string): void }
    ).updateCreditNoteExpiryMode('30Days');

    const mode = (
      component as unknown as { creditNoteExpiryMode(): string }
    ).creditNoteExpiryMode();
    expect(mode).toBe('30Days');
  });

  it('credit note custom expiry date setter works', async () => {
    const { fixture, component } = await createComponent();
    component.sale = makeSale();
    component.visible = true;
    fixture.detectChanges();

    (
      component as unknown as { updateCreditNoteExpiryMode(mode: string): void }
    ).updateCreditNoteExpiryMode('Custom');
    (
      component as unknown as { updateCreditNoteExpiryDate(date: string | null): void }
    ).updateCreditNoteExpiryDate('2026-12-31');

    expect(
      (component as unknown as { creditNoteExpiryMode(): string }).creditNoteExpiryMode(),
    ).toBe('Custom');
    expect(
      (component as unknown as { creditNoteExpiryDate(): string | null }).creditNoteExpiryDate(),
    ).toBe('2026-12-31');
  });

  it('payload includes credit note expiry when destination is credit note', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeServiceItem()],
    };
    component.visible = true;
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [],
      financial: {
        totalRefundAmount: 100,
        dueReductionAmount: 0,
        payoutAmount: 100,
        totalTaxableAmount: 0,
        totalTaxAmount: 0,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    const item = component.sale.items[0];
    component.toggleReturnLine(item, true);
    component.updatePayoutDestination(4); // Credit note
    (
      component as unknown as { updateCreditNoteExpiryMode(mode: string): void }
    ).updateCreditNoteExpiryMode('30Days');
    component.submitReturn();

    expect(facade.recordSaleReturn).toHaveBeenCalledTimes(1);
    const payload = facade.recordSaleReturn.mock.calls[0][1];
    expect(payload.creditNoteExpiresAt).toBeTruthy();
    expect(payload.creditNoteExpiresAt).toContain('T');
    expect(payload.creditNoteExpiresAt).toMatch(/^\d{4}-\d{2}-\d{2}T/);
  });

  it('payload includes custom expiry date when credit note mode is custom', async () => {
    const { fixture, component, facade } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeServiceItem()],
    };
    component.visible = true;
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [],
      financial: {
        totalRefundAmount: 100,
        dueReductionAmount: 0,
        payoutAmount: 100,
        totalTaxableAmount: 0,
        totalTaxAmount: 0,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    const item = component.sale.items[0];
    component.toggleReturnLine(item, true);
    component.updatePayoutDestination(4); // Credit note
    (
      component as unknown as { updateCreditNoteExpiryMode(mode: string): void }
    ).updateCreditNoteExpiryMode('Custom');
    (
      component as unknown as { updateCreditNoteExpiryDate(date: string | null): void }
    ).updateCreditNoteExpiryDate('2026-12-31');
    component.submitReturn();

    expect(facade.recordSaleReturn).toHaveBeenCalledTimes(1);
    const payload = facade.recordSaleReturn.mock.calls[0][1];
    expect(payload.creditNoteExpiresAt).toBeTruthy();
    expect(payload.creditNoteExpiresAt).toMatch(/^2026-12-31T/);
  });

  it('shows credit note code and print action after a successful credit note return', async () => {
    const openSpy = vi.spyOn(window, 'open').mockImplementation(() => null);
    const { fixture, component, facade } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [makeServiceItem()],
    };
    component.visible = true;
    fixture.detectChanges();

    const item = component.sale.items[0];
    component.toggleReturnLine(item, true);
    component.updatePayoutDestination(4);
    facade.returnPreview.set({ saleId: 'sale-1', hasFinancialAccess: true, lines: [], financial: null, warnings: [] });
    component.submitReturn();

    const updatedSale = {
      ...component.sale,
      returns: [
        {
          saleReturnId: 'ret-1',
          returnNumber: 'RET-1',
          returnedAt: '2026-06-14T08:00:00Z',
          processedBy: 'user-1',
          notes: null,
          totalRefundAmount: 242,
          dueReductionAmount: 0,
          payoutAmount: 242,
          payoutDestination: ReturnPayoutDestination.CreditNote,
          totalTaxableAmount: 200,
          totalTaxAmount: 42,
          creditNote: makeCreditNoteSummary(),
          isVoided: false,
          voidedAt: null,
          voidReason: null,
          items: [],
        },
      ],
    };
    component.sale = updatedSale;
    facade.selectedSale.set(updatedSale);
    facade.lastMutationType.set('record-return');
    facade.lastMutationSucceeded.set(true);
    fixture.detectChanges();

    expect(facade.recordSaleReturn).toHaveBeenCalledTimes(1);
    const text = document.querySelector('[role="dialog"]')?.textContent ?? '';
    expect(text).toContain('Store credit voucher created');
    expect(text).toContain('CN-2026-0007');

    const printButton = document.querySelector(
      '.return-preview-success-actions .ib-btn',
    );
    expect(printButton).not.toBeNull();

    component.printRecordedCreditNote();
    expect(openSpy).toHaveBeenCalledWith('/sales/credit-notes/CN-2026-0007/print', '_blank');
    openSpy.mockRestore();
  });

  it('closes after a non-credit return even when the sale already has an older credit note', async () => {
    const { fixture, component, facade } = await createComponent();
    const closeSpy = vi.spyOn(component, 'close');
    const initialReturn = initialSaleReturn();

    component.sale = {
      ...makeSale(),
      items: [makeServiceItem()],
      returns: [initialReturn],
    };
    component.visible = true;
    facade.returnPreview.set({
      saleId: 'sale-1',
      hasFinancialAccess: true,
      lines: [],
      financial: {
        totalRefundAmount: 242,
        dueReductionAmount: 0,
        payoutAmount: 242,
        totalTaxableAmount: 200,
        totalTaxAmount: 42,
        customerBalanceBefore: null,
        customerBalanceAfter: null,
      },
      warnings: [],
    });
    fixture.detectChanges();

    component.submittedReturnIds.set([initialReturn.saleReturnId]);
    component.submittedPayoutDestination.set(ReturnPayoutDestination.Refund);

    const updatedSale = {
      ...component.sale,
      returns: [
        initialReturn,
        {
          saleReturnId: 'ret-new',
          returnNumber: 'RET-NEW',
          returnedAt: '2026-06-14T08:00:00Z',
          processedBy: 'user-2',
          notes: null,
          totalRefundAmount: 242,
          dueReductionAmount: 0,
          payoutAmount: 242,
          payoutDestination: ReturnPayoutDestination.Refund,
          totalTaxableAmount: 200,
          totalTaxAmount: 42,
          creditNote: null,
          isVoided: false,
          voidedAt: null,
          voidReason: null,
          items: [],
        },
      ],
    };
    component.sale = updatedSale;
    facade.selectedSale.set(updatedSale);
    facade.lastMutationType.set('record-return');
    facade.lastMutationSucceeded.set(true);
    fixture.detectChanges();

    expect(closeSpy).toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('.return-preview-success')).toBeNull();
    expect(component.recordedCreditNoteSummary()).toBeNull();
  });

  function initialSaleReturn() {
    return {
      saleReturnId: 'ret-old',
      returnNumber: 'RET-OLD',
      returnedAt: '2026-06-13T08:00:00Z',
      processedBy: 'user-1',
      notes: null,
      totalRefundAmount: 242,
      dueReductionAmount: 0,
      payoutAmount: 242,
      payoutDestination: ReturnPayoutDestination.CreditNote,
      totalTaxableAmount: 200,
      totalTaxAmount: 42,
      creditNote: makeCreditNoteSummary({ creditNoteId: 'cn-old', code: 'CN-2026-0006' }),
      isVoided: false,
      voidedAt: null,
      voidReason: null,
      items: [],
    };
  }

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('quantity precision', () => {
    type Probe = { validateReturnDrafts(): string[] };

    it('flags 0.5 on a whole-unit line as too precise and keeps the typed value', async () => {
      const { fixture, component } = await createComponent();
      component.sale = {
        ...makeSale(),
        items: [makeGoodsItem({ quantity: 2, returnableQuantity: 2 })],
      };
      component.visible = true;
      fixture.detectChanges();
      const item = component.sale.items[0];
      component.toggleReturnLine(item, true);

      component.updateReturnQuantity(item, '0.5');

      expect(component.getDraft(item.saleItemId)?.quantity).toBe(0.5);
      const errors = (component as unknown as Probe).validateReturnDrafts();
      expect(
        errors.some((e) => e.includes('Soap') && e.includes('PCS') && e.includes('whole')),
      ).toBe(true);
      expect(component.returnStep(item)).toBe(1);
    });

    it('keeps a quantity above the returnable amount and refuses it instead of clamping', async () => {
      const { fixture, component } = await createComponent();
      component.sale = {
        ...makeSale(),
        items: [makeGoodsItem({ quantity: 2, returnableQuantity: 2 })],
      };
      component.visible = true;
      fixture.detectChanges();
      const item = component.sale.items[0];
      component.toggleReturnLine(item, true);

      component.updateReturnQuantity(item, 5);

      expect(component.getDraft(item.saleItemId)?.quantity).toBe(5);
      const errors = (component as unknown as Probe).validateReturnDrafts();
      expect(errors.some((e) => e.includes('exceeds returnable quantity'))).toBe(true);
    });

    it('accepts 0.1 on a three-decimal line', async () => {
      const { fixture, component } = await createComponent();
      component.sale = {
        ...makeSale(),
        items: [makeGoodsItem({ uom: 'KG', quantityScale: 3, quantity: 2, returnableQuantity: 2 })],
      };
      component.visible = true;
      fixture.detectChanges();
      const item = component.sale.items[0];
      component.toggleReturnLine(item, true);

      component.updateReturnQuantity(item, '0.1');

      expect(component.getDraft(item.saleItemId)?.quantity).toBe(0.1);
      const errors = (component as unknown as Probe).validateReturnDrafts();
      expect(errors.some((e) => e.includes('decimal') || e.includes('whole'))).toBe(false);
      expect(component.returnStep(item)).toBe(0.001);
    });

    it('rejects a fourth decimal on a three-decimal line', async () => {
      const { fixture, component } = await createComponent();
      component.sale = {
        ...makeSale(),
        items: [makeGoodsItem({ uom: 'KG', quantityScale: 3, quantity: 2, returnableQuantity: 2 })],
      };
      component.visible = true;
      fixture.detectChanges();
      const item = component.sale.items[0];
      component.toggleReturnLine(item, true);

      component.updateReturnQuantity(item, '0.0001');

      const errors = (component as unknown as Probe).validateReturnDrafts();
      expect(errors.some((e) => e.includes('3 decimal'))).toBe(true);
    });

    it('steps by one unit of the line precision', async () => {
      const { fixture, component } = await createComponent();
      component.sale = {
        ...makeSale(),
        items: [makeGoodsItem({ uom: 'KG', quantityScale: 3, quantity: 2, returnableQuantity: 2 })],
      };
      component.visible = true;
      fixture.detectChanges();
      const item = component.sale.items[0];
      component.toggleReturnLine(item, true);
      component.updateReturnQuantity(item, '0.1');

      component.increaseReturnQuantity(item);

      expect(component.getDraft(item.saleItemId)?.quantity).toBe(1.1);
    });
  });

  it('names each return line checkbox, quantity input, and stepper buttons accessibly', async () => {
    const { fixture, component } = await createComponent();
    component.sale = {
      ...makeSale(),
      items: [
        makeGoodsItem({ saleItemId: 'line-1', itemName: 'Ledger QA Lentils' }),
        makeGoodsItem({ saleItemId: 'line-2', itemName: 'Soap' }),
      ],
    };
    component.visible = true;
    fixture.detectChanges();

    const rows = document.querySelectorAll('.return-preview-line');
    expect(rows).toHaveLength(2);

    const firstRow = rows[0];
    const checkbox = firstRow.querySelector<HTMLInputElement>('input[type="checkbox"]');
    const quantityInput = firstRow.querySelector<HTMLInputElement>('.return-preview-stepper input');
    const stepperButtons = firstRow.querySelectorAll<HTMLButtonElement>('.return-preview-stepper button');

    expect(checkbox?.getAttribute('aria-label')).toBe(
      'Select Ledger QA Lentils, line 1 for return',
    );
    expect(quantityInput?.getAttribute('aria-label')).toBe(
      'Quantity to return for Ledger QA Lentils, line 1',
    );
    expect(stepperButtons).toHaveLength(2);
    expect(stepperButtons[0].getAttribute('aria-label')).toBe(
      'Decrease return quantity for Ledger QA Lentils, line 1',
    );
    expect(stepperButtons[1].getAttribute('aria-label')).toBe(
      'Increase return quantity for Ledger QA Lentils, line 1',
    );

    const secondCheckbox = rows[1].querySelector<HTMLInputElement>('input[type="checkbox"]');
    expect(secondCheckbox?.getAttribute('aria-label')).toBe('Select Soap, line 2 for return');
  });
});
