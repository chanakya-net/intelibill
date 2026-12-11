import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import type { ShopTaxRegime } from './shop.service';

export type GstCataloguePricePolicy = 'KeepSellingPrice' | 'AddGstToSellingPrice';
export type GstCatalogueSellableKind = 'Item' | 'Service';
export type GstCatalogueScanStatus = 'Queued' | 'Running' | 'Completed' | 'Failed' | 'Superseded';
export type GstCatalogueScanRowStatus =
  | 'Pending'
  | 'ReadyToApply'
  | 'NeedsReview'
  | 'Applied'
  | 'FailedLookup'
  | 'Stale';

export interface PendingGstLotDto {
  readonly batchId: string;
  readonly batchNumber: string;
  readonly quantity: number;
  readonly salesPrice: number;
  readonly mrp: number;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly version: number;
}

export interface PendingGstItemDto {
  readonly itemId: string;
  readonly name: string;
  readonly barcode: string;
  readonly uom: string;
  readonly hsnCode: string | null;
  readonly supplyClass: GstSupplyClass;
  readonly defaultTaxRatePercent: number;
  readonly defaultTaxIncluded: boolean;
  readonly version: number;
  readonly salesGstApprovedRevision: number | null;
  readonly lots: readonly PendingGstLotDto[];
}

export interface PendingGstServiceDto {
  readonly serviceId: string;
  readonly code: string;
  readonly name: string;
  readonly price: number;
  readonly hsnCode: string | null;
  readonly supplyClass: GstSupplyClass;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly version: number;
  readonly salesGstApprovedRevision: number | null;
}

export interface PendingGstApprovalSummaryDto {
  readonly taxProfileRevision: number;
  readonly gstConversionRevision: number | null;
  readonly taxRegime: ShopTaxRegime;
  readonly minimumHsnDigits: number | null;
  readonly pendingItemCount: number;
  readonly pendingServiceCount: number;
  readonly items: readonly PendingGstItemDto[];
  readonly services: readonly PendingGstServiceDto[];
}

export interface ApproveLotGstOverride {
  readonly batchId: string;
  readonly expectedBatchVersion: number;
  readonly taxRatePercent?: number | null;
  readonly pricePolicy?: GstCataloguePricePolicy | null;
  readonly salesPrice?: number | null;
}

export interface ApproveItemGstRequest {
  readonly expectedItemVersion: number;
  readonly expectedActivationRevision: number;
  readonly hsnCode: string | null;
  readonly supplyClass: GstSupplyClass;
  readonly defaultTaxRatePercent: number;
  readonly pricePolicy: GstCataloguePricePolicy;
  readonly lotOverrides?: readonly ApproveLotGstOverride[];
}

export interface ApproveServiceGstRequest {
  readonly expectedServiceVersion: number;
  readonly expectedActivationRevision: number;
  readonly hsnCode: string | null;
  readonly supplyClass: GstSupplyClass;
  readonly taxRatePercent: number;
  readonly pricePolicy: GstCataloguePricePolicy;
  readonly price?: number | null;
}

export interface ApproveSellableResultDto {
  readonly kind: GstCatalogueSellableKind;
  readonly sellableId: string;
  readonly newVersion: number;
  readonly approvedRevision: number;
  readonly hsnCode: string | null;
  readonly supplyClass: GstSupplyClass;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly representativeFinalPrice: number | null;
}

export interface StartGstCatalogueScanRequest {
  readonly targetTaxRegime?: ShopTaxRegime | null;
  readonly targetGstin?: string | null;
  readonly targetStateCode?: string | null;
  readonly targetEffectiveDate?: string | null;
}

export interface GstCatalogueScanSummaryDto {
  readonly scanId: string;
  readonly status: GstCatalogueScanStatus;
  readonly targetMode: 'Draft' | 'Committed';
  readonly targetTaxProfileRevision: number | null;
  readonly targetTaxRegime: ShopTaxRegime;
  readonly targetGstin: string | null;
  readonly targetStateCode: string;
  readonly targetEffectiveDate: string;
  readonly targetMinHsnDigits: number;
  readonly totalCount: number;
  readonly scannedCount: number;
  readonly readyCount: number;
  readonly needsReviewCount: number;
  readonly appliedCount: number;
  readonly failedCount: number;
  readonly createdAt: string;
  readonly completedAt: string | null;
  readonly matchesActiveProfile: boolean;
}

export interface GstCatalogueScanRowDto {
  readonly rowId: string;
  readonly sellableKind: GstCatalogueSellableKind;
  readonly sellableId: string;
  readonly displayName: string;
  readonly variantKey: string | null;
  readonly barcode: string | null;
  readonly uom: string | null;
  readonly currentSellingPrice: number | null;
  readonly currentHsnCode: string | null;
  readonly currentSupplyClass: GstSupplyClass;
  readonly currentTaxRatePercent: number | null;
  readonly currentTaxIncluded: boolean;
  readonly status: GstCatalogueScanRowStatus;
  readonly proposedHsnCode: string | null;
  readonly proposedSupplyClass: GstSupplyClass | null;
  readonly proposedTaxRatePercent: number | null;
  readonly evidenceSource: string;
  readonly evidenceSummary: string | null;
  readonly reviewReasonCode: string | null;
  readonly groupKey: string | null;
  readonly rowVersion: number;
  readonly evaluatedAt: string | null;
}

export interface GstCatalogueScanDetailsDto {
  readonly scan: GstCatalogueScanSummaryDto;
  readonly page: number;
  readonly pageSize: number;
  readonly filteredTotalCount: number;
  readonly rows: readonly GstCatalogueScanRowDto[];
}

export interface BulkSelectionRowRef {
  readonly rowId: string;
  readonly expectedRowVersion: number;
  readonly overrideHsnCode?: string | null;
  readonly overrideSupplyClass?: GstSupplyClass | null;
  readonly overrideTaxRatePercent?: number | null;
}

export interface BulkApplyGroupOverride {
  readonly hsnCode: string | null;
  readonly supplyClass: GstSupplyClass;
  readonly taxRatePercent: number;
}

export interface PreviewBulkGstApplyRequest {
  readonly activationRevision: number;
  readonly selectionMode: 'AllReady' | 'Rows' | 'Group';
  readonly pricePolicy: GstCataloguePricePolicy;
  readonly rows?: readonly BulkSelectionRowRef[];
  readonly excludedRowIds?: readonly string[];
  readonly groupKey?: string | null;
  readonly groupOverride?: BulkApplyGroupOverride | null;
}

export interface BulkPreviewRateBreakdownDto {
  readonly taxRatePercent: number;
  readonly supplyClass: GstSupplyClass;
  readonly count: number;
}

export interface BulkPreviewSampleRowDto {
  readonly rowId: string;
  readonly sellableKind: GstCatalogueSellableKind;
  readonly sellableId: string;
  readonly displayName: string;
  readonly proposedHsnCode: string | null;
  readonly proposedSupplyClass: GstSupplyClass;
  readonly proposedTaxRatePercent: number;
  readonly currentSellingPrice: number | null;
  readonly proposedFinalPrice: number | null;
  readonly requiresPriceRevalidation: boolean;
}

export interface BulkGstApplyPreviewDto {
  readonly scanId: string;
  readonly activationRevision: number;
  readonly pricePolicy: GstCataloguePricePolicy;
  readonly selectedCount: number;
  readonly staleCount: number;
  readonly revalidationRequiredCount: number;
  readonly selectionHash: string;
  readonly breakdown: readonly BulkPreviewRateBreakdownDto[];
  readonly samples: readonly BulkPreviewSampleRowDto[];
  readonly resolvedRows: readonly BulkSelectionRowRef[];
}

export interface ExecuteBulkGstApplyRequest {
  readonly operationKey: string;
  readonly activationRevision: number;
  readonly pricePolicy: GstCataloguePricePolicy;
  readonly rows: readonly BulkSelectionRowRef[];
}

export interface BulkApplyRowOutcomeDto {
  readonly rowId: string;
  readonly sellableKind: GstCatalogueSellableKind;
  readonly sellableId: string;
  readonly displayName: string;
  readonly outcome: string;
  readonly reasonCode: string | null;
  readonly approvedRevision: number | null;
}

export interface BulkGstApplyResultDto {
  readonly bulkApplyId: string;
  readonly scanId: string;
  readonly operationKey: string;
  readonly activationRevision: number;
  readonly pricePolicy: GstCataloguePricePolicy;
  readonly status: 'Running' | 'Completed' | 'PartialFailure';
  readonly totalCount: number;
  readonly appliedCount: number;
  readonly staleCount: number;
  readonly failedCount: number;
  readonly createdAt: string;
  readonly completedAt: string | null;
  readonly results: readonly BulkApplyRowOutcomeDto[];
}
