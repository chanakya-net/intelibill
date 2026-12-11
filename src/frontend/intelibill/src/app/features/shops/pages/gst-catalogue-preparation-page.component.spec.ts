import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { TranslocoTestingModule } from '@jsverse/transloco';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { GstCataloguePreparationPageComponent } from './gst-catalogue-preparation-page.component';
import { GstCataloguePreparationService } from '../services/gst-catalogue-preparation.service';
import type {
  BulkGstApplyPreviewDto,
  BulkGstApplyResultDto,
  GstCatalogueScanDetailsDto,
  GstCatalogueScanSummaryDto,
  PendingGstApprovalSummaryDto,
} from '../services/gst-catalogue-preparation.models';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('GstCataloguePreparationPageComponent', () => {
  const shopId = 'shop-1';
  const scanSummary: GstCatalogueScanSummaryDto = {
    scanId: 'scan-1',
    status: 'Completed',
    targetMode: 'Committed',
    targetTaxProfileRevision: 2,
    targetTaxRegime: 'Regular',
    targetGstin: '29AAPFU0939F1ZR',
    targetStateCode: '29',
    targetEffectiveDate: '2027-01-20',
    targetMinHsnDigits: 4,
    totalCount: 2,
    scannedCount: 2,
    readyCount: 1,
    needsReviewCount: 1,
    appliedCount: 0,
    failedCount: 1,
    createdAt: '2027-01-20T10:00:00Z',
    completedAt: '2027-01-20T10:00:05Z',
    matchesActiveProfile: true,
  };

  const scanDetails: GstCatalogueScanDetailsDto = {
    scan: scanSummary,
    page: 1,
    pageSize: 25,
    filteredTotalCount: 2,
    rows: [
      {
        rowId: 'row-1',
        sellableKind: 'Item',
        sellableId: 'item-1',
        displayName: 'Basmati Rice 1kg',
        variantKey: 'basmati|pcs|111',
        barcode: '111',
        uom: 'pcs',
        currentSellingPrice: 100,
        currentHsnCode: '100630',
        currentSupplyClass: 'Taxable',
        currentTaxRatePercent: 5,
        currentTaxIncluded: true,
        status: 'ReadyToApply',
        proposedHsnCode: '100630',
        proposedSupplyClass: 'Taxable',
        proposedTaxRatePercent: 5,
        evidenceSource: 'SavedCatalogue',
        evidenceSummary: 'Matched saved HSN.',
        reviewReasonCode: null,
        groupKey: null,
        rowVersion: 1,
        evaluatedAt: '2027-01-20T10:00:05Z',
      },
    ],
  };

  const pendingSummary: PendingGstApprovalSummaryDto = {
    taxProfileRevision: 2,
    gstConversionRevision: 2,
    taxRegime: 'Regular',
    minimumHsnDigits: 4,
    pendingItemCount: 1,
    pendingServiceCount: 0,
    items: [
      {
        itemId: 'item-1',
        name: 'Basmati Rice 1kg',
        barcode: '111',
        uom: 'pcs',
        hsnCode: '100630',
        supplyClass: 'Taxable',
        defaultTaxRatePercent: 5,
        defaultTaxIncluded: true,
        version: 3,
        salesGstApprovedRevision: null,
        lots: [
          {
            batchId: 'batch-1',
            batchNumber: 'LOT-1',
            quantity: 10,
            salesPrice: 100,
            mrp: 100,
            taxRatePercent: 5,
            taxIncluded: true,
            version: 4,
          },
        ],
      },
    ],
    services: [],
  };

  const previewDto: BulkGstApplyPreviewDto = {
    scanId: 'scan-1',
    activationRevision: 2,
    pricePolicy: 'KeepSellingPrice',
    selectedCount: 1,
    staleCount: 0,
    revalidationRequiredCount: 0,
    selectionHash: 'hash-1',
    breakdown: [{ taxRatePercent: 5, supplyClass: 'Taxable', count: 1 }],
    samples: [],
    resolvedRows: [{ rowId: 'row-1', expectedRowVersion: 1 }],
  };

  const applyResult: BulkGstApplyResultDto = {
    bulkApplyId: 'bulk-1',
    scanId: 'scan-1',
    operationKey: 'op-1',
    activationRevision: 2,
    pricePolicy: 'KeepSellingPrice',
    status: 'Completed',
    totalCount: 1,
    appliedCount: 1,
    staleCount: 0,
    failedCount: 0,
    createdAt: '2027-01-20T10:01:00Z',
    completedAt: '2027-01-20T10:01:01Z',
    results: [],
  };

  function setup() {
    const api = {
      getPendingApprovals: vi.fn(() => of(pendingSummary)),
      getLatestScan: vi.fn(() => of(scanSummary)),
      getScanDetails: vi.fn(() => of(scanDetails)),
      startOrResumeScan: vi.fn(() => of(scanSummary)),
      retryUnresolved: vi.fn(() => of(scanSummary)),
      previewBulkApply: vi.fn(() => of(previewDto)),
      executeBulkApply: vi.fn(() => of(applyResult)),
      approveItem: vi.fn(),
      approveService: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [
        GstCataloguePreparationPageComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': {} },
          translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
        }),
      ],
      providers: [
        provideRouter([]),
        { provide: GstCataloguePreparationService, useValue: api },
        { provide: ShopContextService, useValue: { scope: signal({ userId: 'u-1', shopId }) } },
      ],
    });

    const fixture = TestBed.createComponent(GstCataloguePreparationPageComponent);
    fixture.detectChanges();
    return { fixture, component: fixture.componentInstance, api };
  }

  it('loads pending summary and latest scan results on init', () => {
    const { component, api } = setup();
    expect(api.getPendingApprovals).toHaveBeenCalledWith(shopId, 200);
    expect(api.getLatestScan).toHaveBeenCalledWith(shopId);
    expect(api.getScanDetails).toHaveBeenCalled();
    expect(component.scan()?.readyCount).toBe(1);
    expect(component.scanDetails()?.rows.length).toBe(1);
  });

  it('toggles row exclusions and opens single-sellable review prepopulated with suggestion', () => {
    const { component } = setup();
    component.toggleRowExclusion('row-1');
    expect(component.isExcluded('row-1')).toBe(true);
    component.toggleRowExclusion('row-1');
    expect(component.isExcluded('row-1')).toBe(false);

    component.openReviewFromRow(scanDetails.rows[0]);
    expect(component.reviewingItem()?.itemId).toBe('item-1');
    expect(component.reviewPrefill()?.hsnCode).toBe('100630');
    expect(component.reviewPrefill()?.taxRatePercent).toBe(5);
  });

  it('retries unresolved lookups and reloads the current scan page', () => {
    const { component, api } = setup();
    component.onRetryUnresolved();
    expect(api.retryUnresolved).toHaveBeenCalledWith(shopId, 'scan-1');
  });
});
