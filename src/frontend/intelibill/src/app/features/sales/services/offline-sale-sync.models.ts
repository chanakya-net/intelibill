import type { OfflineExpiryLineEvidence } from '../../expiry/services/expiry.models';
import type { OfflineSaleLicenceEvidence } from './offline-sale-core.types';
import type { TillSourceFields } from '../../tills/services/till-source.service';
import type { InvoiceDocumentBuyer, InvoiceDocumentLine } from './invoice-document.models';

export interface OfflineSalesSyncLineRequest {
  readonly expiryEvidence?: OfflineExpiryLineEvidence | null;
  readonly barcode: string;
  readonly batchNumber: string;
  readonly itemName: string;
  readonly quantity: number;
  readonly costPrice: number;
  readonly salesPrice: number;
  readonly mrp: number;
  readonly taxRatePercent: number;
  readonly isPriceIncludingTax: boolean;
  readonly inventoryBatchId: string;
  readonly preTaxAmountBeforeDiscount: number;
  readonly itemDiscountAmount: number;
  readonly saleDiscountAmount: number;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly totalAmount: number;
  readonly configuredBatchRuleId: string | null;
  readonly configuredBatchRulePercentage: number | null;
  readonly itemDiscountOverrideType: number;
  readonly itemDiscountOverrideValue: number;
  readonly hsnCode: string | null;
  readonly lineType?: string;
  readonly serviceId?: string | null;
}

export interface OfflineSaleSyncRequest extends TillSourceFields {
  readonly frozenReceipt?: {
    readonly buyer: InvoiceDocumentBuyer;
    readonly lines: readonly Pick<InvoiceDocumentLine, 'uom' | 'supplyClass'>[];
  };
  readonly licenceEvidence?: OfflineSaleLicenceEvidence;
  readonly tillBusinessDate?: string;
  readonly tillCashierId?: string;
  readonly clientSaleId: string;
  readonly invoiceNumber: string;
  readonly soldAt: string;
  readonly customerId: string | null;
  readonly customerName: string | null;
  readonly customerPhone: string | null;
  readonly paymentMethod: number;
  readonly paidAmount: number;
  readonly dueAmount: number;
  readonly subtotalBeforeDiscount: number;
  readonly totalBeforeDiscount: number;
  readonly totalDiscountAmount: number;
  readonly totalTaxAmount: number;
  readonly totalAmount: number;
  readonly saleDiscountOverrideType: number;
  readonly saleDiscountOverrideValue: number;
  readonly configuredSaleRuleId: string | null;
  readonly configuredSaleRuleType: string | null;
  readonly configuredSaleRulePercentage: number | null;
  readonly configuredSaleRuleThresholdAmount: number | null;
  /** Arithmetic contract the amounts were frozen under; the server holds any other version for review. */
  readonly calculationVersion: number;
  /** The signed-in user who issued the invoice; the server holds an invoice from anyone else for review. */
  readonly issuedByUserId: string;
  readonly items: readonly OfflineSalesSyncLineRequest[];
}

export interface OfflineSalesSyncRequest {
  readonly deviceId: string;
  readonly sales: readonly OfflineSaleSyncRequest[];
}

// ─── Credit note verify ───────────────────────────────────────────────────────

export interface OfflineSaleSyncErrorDto {
  readonly code: string;
  readonly message: string;
}

export interface OfflineSaleSyncResultDto {
  readonly clientSaleId: string;
  readonly status: string;
  readonly saleId: string | null;
  readonly invoiceNumber: string | null;
  readonly errors: readonly OfflineSaleSyncErrorDto[];
  readonly warnings: readonly string[];
  readonly reviewCaseId?: string | null;
  readonly mismatches?: readonly OfflineArithmeticMismatchDto[];
}

export interface OfflineArithmeticMismatchDto {
  readonly path: string;
  readonly supplied: number | null;
  readonly expected: number | null;
  readonly code: string;
}

export interface OfflineSalesSyncResponseDto {
  readonly results: readonly OfflineSaleSyncResultDto[];
}
