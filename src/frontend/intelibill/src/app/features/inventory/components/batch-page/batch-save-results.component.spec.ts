import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { beforeEach, describe, expect, it } from 'vitest';

import { BatchDraftStateService } from '../../services/batch-draft-state.service';
import { BatchSaveResultsComponent } from './batch-save-results.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('BatchSaveResultsComponent', () => {
  const draftState = {
    pendingRows: signal<unknown[]>([]),
    loadingDraft: signal(false),
    hasInterruptedSubmission: signal(false),
  };

  function setup(isSaving = false) {
    TestBed.configureTestingModule({
      imports: [BatchSaveResultsComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
      providers: [{ provide: BatchDraftStateService, useValue: draftState }],
    });

    const fixture = TestBed.createComponent(BatchSaveResultsComponent);
    fixture.componentInstance.isSaving = isSaving;
    fixture.componentInstance.saveSummary = {
      requestedCount: 1,
      successCount: 0,
      failedCount: 1,
      succeeded: [],
      failed: [
        {
          clientRowId: 'row-1',
          itemName: 'Milk',
          barcode: 'B001',
          errors: [{ code: 'Inventory.Rule', description: 'Row failed' }],
        },
      ],
    };
    fixture.detectChanges();
    return fixture;
  }

  function setupWithSuccessRows() {
    TestBed.configureTestingModule({
      imports: [BatchSaveResultsComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
      providers: [{ provide: BatchDraftStateService, useValue: draftState }],
    });

    const fixture = TestBed.createComponent(BatchSaveResultsComponent);
    fixture.componentInstance.saveSummary = {
      requestedCount: 1,
      successCount: 1,
      failedCount: 0,
      succeeded: [
        {
          clientRowId: 'row-1',
          result: {
            itemId: 'item-1',
            itemName: 'Milk',
            barcode: 'B001',
            inventoryBatchId: 'batch-1',
            batchNumber: 'BN-1',
            batchQuantity: 3,
            totalQuantity: 3,
            supplierId: null,
            stockTransactionId: 'tx-1',
            performedAt: new Date().toISOString(),
          },
        },
      ],
      failed: [],
    };
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => {
    draftState.pendingRows.set([
      {
        clientRowId: 'row-1',
        itemName: 'Milk',
        barcode: 'B001',
        itemDescription: null,
        uom: 'ltr',
        batchNumber: 'BN-1',
        quantity: 1,
        totalPurchaseCost: 42,
        mrp: 50,
        salesPrice: 48,
        taxRatePercent: 18,
        taxIncluded: true,
        purchaseTaxIncluded: true,
        hsnCode: null,
        expiryDate: null,
        manufacturingDate: null,
        supplierId: null,
        referenceNumber: null,
        notes: null,
        performedAt: new Date().toISOString(),
      },
    ]);
    draftState.loadingDraft.set(false);
  });

  it('renders save summary and pending rows', () => {
    const fixture = setup();

    expect(fixture.debugElement.query(By.css('.save-summary'))).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Milk');
    expect(fixture.nativeElement.textContent).toContain('Row failed');
  });

  it('desktop table shows only Product Name, Quantity, Sales Price, Actions columns', () => {
    const fixture = setup();
    const headers = fixture.debugElement.queryAll(By.css('.desktop-pending-table th'));
    const headerTexts = headers.map((h) => h.nativeElement.textContent?.trim());

    expect(headerTexts.length).toBe(4);
    // In test, Transloco shows keys without translating
    expect(headerTexts.some((t) => t?.includes('inventory.name'))).toBe(true);
    expect(headerTexts.some((t) => t?.includes('inventory.quantity'))).toBe(true);
    expect(headerTexts.some((t) => t?.includes('inventory.salesPrice'))).toBe(true);
    expect(headerTexts.some((t) => t?.includes('inventory.actions'))).toBe(true);
  });

  it('desktop table displays error text under Product Name', () => {
    const fixture = setup();
    const productCell = fixture.debugElement.query(By.css('.desktop-pending-table td'));

    expect(productCell).not.toBeNull();
    expect(productCell.nativeElement.textContent).toContain('Milk');
    expect(productCell.nativeElement.textContent).toContain('Row failed');
  });

  it('empty state colspan matches simplified column count', () => {
    draftState.pendingRows.set([]);
    const fixture = setup();

    const emptyTd = fixture.debugElement.query(By.css('.desktop-pending-table td[colspan]'));
    expect(emptyTd?.nativeElement.getAttribute('colspan')).toBe('4');
  });

  it('emits row actions and footer actions', () => {
    const fixture = setup();
    const component = fixture.componentInstance;
    const edits: string[] = [];
    const removals: string[] = [];
    let clearCount = 0;
    let saveCount = 0;
    component.editRow.subscribe((value) => edits.push(value));
    component.removeRow.subscribe((value) => removals.push(value));
    component.clearAll.subscribe(() => clearCount++);
    component.saveAll.subscribe(() => saveCount++);

    const desktopActionButtons = fixture.debugElement.queryAll(By.css('.desktop-pending-table .row-actions button'));
    expect(desktopActionButtons.length).toBe(2);
    desktopActionButtons[0].triggerEventHandler('click');
    desktopActionButtons[1].triggerEventHandler('click');
    fixture.debugElement.queryAll(By.css('.table-actions button'))[0].triggerEventHandler('click');
    fixture.debugElement.queryAll(By.css('.table-actions button'))[1].triggerEventHandler('click');

    expect(edits).toEqual(['row-1']);
    expect(removals).toEqual(['row-1']);
    expect(clearCount).toBe(1);
    expect(saveCount).toBe(1);
  });

  it('shows print labels action when rows succeeded and emits successful rows', () => {
    const fixture = setupWithSuccessRows();
    const component = fixture.componentInstance;
    const printed: { result: { batchQuantity: number } }[] = [];
    component.printSuccessfulRows.subscribe((value) => printed.push(...value));

    const printButton = fixture.debugElement.query(By.css('.table-actions button[data-testid="print-successful-rows"]'));
    expect(printButton).not.toBeNull();
    printButton.triggerEventHandler('click');

    expect(printed).toHaveLength(1);
    expect(printed[0].result.batchQuantity).toBe(3);
  });

  it('desktop actions buttons respect isSaving state', () => {
    const fixture = setup(true);
    const buttons = fixture.debugElement.queryAll(By.css('.desktop-pending-table .row-actions button'));

    buttons.forEach((btn) => {
      expect(btn.nativeElement.disabled).toBe(true);
    });
  });

  it('shows a translated key for a quantity precision refusal instead of the server text', () => {
    const fixture = setup();
    fixture.componentInstance.saveSummary = {
      requestedCount: 1,
      successCount: 0,
      failedCount: 1,
      succeeded: [],
      failed: [
        {
          clientRowId: 'row-1',
          itemName: 'Rice',
          barcode: 'B001',
          errors: [{ code: 'Inventory.QuantityPrecisionExceeded', description: 'English server text' }],
        },
      ],
    };

    const text = fixture.componentInstance.failedRowErrorTextById().get('row-1');
    expect(text).toContain('inventory.quantityPrecisionExceeded');
    expect(text).not.toContain('English server text');
  });
});
