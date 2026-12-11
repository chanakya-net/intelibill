import type { ProfitLossRowEconomicsDto, ProfitLossEconomicsDto } from './sale.models';

export type ProfitLossReportRowType =
  | 'Sale'
  | 'SaleReturn'
  | 'InventoryAdjustment'
  | 'saleCancellation';
export type ProfitLossReportTypeFilter =
  | 'all'
  | 'sale'
  | 'saleReturn'
  | 'inventoryAdjustment'
  | 'saleCancellation';

export interface ProfitLossReportItemDto {
  readonly economics?: ProfitLossRowEconomicsDto | null;
  readonly isReversal?: boolean;
  readonly saleId: string | null;
  readonly referenceNumber: string;
  readonly occurredAt: string;
  readonly partyName: string | null;
  readonly totalCost: number;
  readonly wastageCost: number;
  readonly revenueBeforeTax: number;
  readonly revenueAfterTax: number;
  readonly profitBeforeTax: number;
  readonly profitAfterTax: number;
  readonly marginPercent: number | null;
  readonly rowType: ProfitLossReportRowType;
  readonly inventoryAdjustmentId: string | null;
}

export interface ProfitLossReportQueryParams {
  readonly from?: string;
  readonly to?: string;
  readonly type?: ProfitLossReportTypeFilter;
  readonly search?: string;
  readonly page?: number;
  readonly pageSize?: number;
}

export interface ProfitLossSummaryDto {
  readonly cancellationAmount?: number;
  readonly cancellationCount?: number;
  readonly economics?: ProfitLossEconomicsDto | null;
  readonly netProfitAfterTax: number;
  readonly revenueIncludingTax: number;
  readonly totalCost: number;
  readonly averageMarginPercent: number | null;
  readonly invoiceCount: number;
  readonly returnCount: number;
  readonly adjustmentCount: number;
}

export interface ProfitLossAppliedFiltersDto {
  readonly from: string;
  readonly to: string;
  readonly type: ProfitLossReportTypeFilter;
  readonly search: string | null;
  readonly pageNumber: number;
  readonly pageSize: number;
}

export interface ProfitLossReportResultDto {
  readonly items: readonly ProfitLossReportItemDto[];
  readonly totalCount: number;
  readonly pageNumber: number;
  readonly pageSize: number;
  readonly summary: ProfitLossSummaryDto;
  readonly appliedFilters: ProfitLossAppliedFiltersDto;
}

export type CreditNoteStatus = 'Active' | 'Voided' | 'FullyRedeemed' | 'Expired';

export type CreditNoteListStatusFilter = 'all' | CreditNoteStatus;

export interface CreditNoteVerifyResponseDto {
  readonly creditNoteId: string;
  readonly code: string;
  readonly availableBalance: number;
  readonly expiresAt: string | null;
  readonly status: CreditNoteStatus;
  readonly originalAmount?: number;
  readonly isVoided?: boolean;
  readonly saleReturnId?: string;
  readonly reason?: string;
  readonly voidReason?: string | null;
  readonly returnNumber?: string;
  readonly invoiceNumber?: string;
  readonly customerName?: string | null;
}

export type CreditNoteDetailDto = CreditNoteVerifyResponseDto;

export interface CreditNoteListItemDto {
  readonly creditNoteId: string;
  readonly code: string;
  readonly status: CreditNoteStatus;
  readonly originalAmount: number;
  readonly availableBalance: number;
  readonly expiresAt: string | null;
  readonly issuedAt: string;
  readonly saleReturnId: string;
  readonly returnNumber: string;
  readonly saleId: string;
  readonly invoiceNumber: string;
  readonly customerName: string | null;
}

export interface CreditNotesQueryParams {
  readonly search?: string;
  readonly status?: CreditNoteStatus;
  readonly page?: number;
  readonly pageSize?: number;
}

export interface CreditNotesResultDto {
  readonly items: readonly CreditNoteListItemDto[];
  readonly totalCount: number;
  readonly pageNumber: number;
  readonly pageSize: number;
}

export interface CreditNotePrintDto {
  readonly creditNoteId: string;
  readonly code: string;
  readonly status: string;
  readonly isUsable: boolean;
  readonly originalAmount: number;
  readonly availableBalance: number;
  readonly issuedAt: string;
  readonly expiresAt: string | null;
  readonly saleId: string;
  readonly invoiceNumber: string;
  readonly saleReturnId: string;
  readonly returnNumber: string;
  readonly customerDisplayName: string;
  readonly reason: string;
  readonly voidReason: string | null;
}
