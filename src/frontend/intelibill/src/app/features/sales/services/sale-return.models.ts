import type { TenderLine, TillSettlementEvidence } from '../../tills/services/till.models';
import type { TillSourceFields } from '../../tills/services/till-source.service';
import type { GstCreditNoteSummary } from './gst-credit-note.models';
import type { ReturnPayoutDestination } from './sale.models';

export interface SaleReturnDto {
  readonly refundTender?: TenderLine | null;
  readonly refundConfirmed?: boolean | null;
  readonly voidSettlementEvidence?:
    | TillSettlementEvidence
    | null;
  readonly saleReturnId: string;
  readonly returnNumber: string;
  readonly returnedAt: string;
  readonly processedBy?: string;
  readonly notes?: string | null;
  readonly totalRefundAmount: number;
  readonly dueReductionAmount: number;
  readonly payoutAmount: number;
  readonly payoutDestination?: ReturnPayoutDestination | null;
  readonly totalTaxableAmount?: number;
  readonly totalTaxAmount?: number;
  readonly creditNote?: SaleReturnCreditNoteSummaryDto | null;
  readonly gstCreditNote?: GstCreditNoteSummary | null;
  readonly isVoided: boolean;
  readonly voidedAt: string | null;
  readonly voidReason: string | null;
  readonly items: readonly SaleReturnItemDto[];
}

export interface SaleReturnItemDto {
  readonly quarantineChangeId?: string | null;
  readonly quarantinedQuantity?: number;
  readonly dispositionReasonCode?: string | null;
  readonly saleReturnItemId: string;
  readonly saleItemId: string;
  readonly quantity: number;
  readonly condition: SaleReturnCondition | null;
  readonly approvedRefundAmount: number;
  readonly taxableAmount?: number;
  readonly taxAmount?: number;
  readonly notes?: string | null;
}

export interface SaleReturnCreditNoteSummaryDto {
  readonly creditNoteId: string;
  readonly code: string;
  readonly originalAmount: number;
  readonly availableBalance: number;
  readonly expiresAt: string | null;
  readonly reason: string;
}

/** A credit note redeemed against this sale (not one its returns issued). */
export interface SaleCreditNoteRedemptionDto {
  readonly creditNoteId: string;
  readonly code: string;
  readonly appliedAmount: number;
}

export type SaleReturnCondition = 1 | 2;

export const SALE_RETURN_CONDITIONS: { value: SaleReturnCondition; labelKey: string }[] = [
  { value: 1, labelKey: 'sales.returns.preview.conditions.restockable' },
  { value: 2, labelKey: 'sales.returns.preview.conditions.wastage' },
];

export interface PreviewSaleReturnItemRequest {
  readonly saleItemId: string;
  readonly quantity: number;
  readonly lineType?: 'Goods' | 'Service';
  readonly condition: SaleReturnCondition | null;
  readonly approvedRefundAmount: number | null;
  readonly notes: string | null;
}

export interface PreviewSaleReturnRequest {
  readonly dueReductionOverrideAmount: number | null;
  readonly dueOverrideReason: string | null;
  readonly items: readonly PreviewSaleReturnItemRequest[];
}

export interface RecordSaleReturnRequest extends PreviewSaleReturnRequest, TillSourceFields {
  readonly payoutDestination: ReturnPayoutDestination | null;
  readonly notes: string | null;
}

export interface VoidSaleReturnRequest extends TillSourceFields {
  readonly reason: string;
}

export interface VoidCreditNoteRequest {
  readonly reason: string;
}

export interface SaleReturnPreviewLineFinancialDto {
  readonly originalCostPrice: number;
  readonly originalSalesPrice: number;
  readonly originalTaxRatePercent: number;
  readonly originalIsPriceIncludingTax: boolean;
  readonly maxRefundAmount: number;
  readonly approvedRefundAmount: number;
  readonly taxableAmount: number;
  readonly taxAmount: number;
}

export interface SaleReturnPreviewLineDto {
  readonly physicalRestorationQuantity?: number;
  readonly quarantinedQuantity?: number;
  readonly dispositionReasonCode?: string | null;
  readonly saleItemId: string;
  readonly itemId: string | null;
  readonly inventoryBatchId: string | null;
  readonly requestedQuantity: number;
  readonly returnedQuantity: number;
  readonly returnableQuantity: number;
  readonly condition: SaleReturnCondition | null;
  readonly willRestock: boolean;
  readonly financial: SaleReturnPreviewLineFinancialDto | null;
}

export interface SaleReturnPreviewFinancialDto {
  readonly totalRefundAmount: number;
  readonly dueReductionAmount: number;
  readonly payoutAmount: number;
  readonly totalTaxableAmount: number;
  readonly totalTaxAmount: number;
  readonly customerBalanceBefore: number | null;
  readonly customerBalanceAfter: number | null;
}

export interface SaleReturnPreviewWarningDto {
  readonly code: string;
  readonly message: string;
  readonly severity: string;
}

export interface SaleReturnPreviewDto {
  readonly saleId: string;
  readonly hasFinancialAccess: boolean;
  readonly lines: readonly SaleReturnPreviewLineDto[];
  readonly financial: SaleReturnPreviewFinancialDto | null;
  readonly warnings: readonly SaleReturnPreviewWarningDto[];
}
