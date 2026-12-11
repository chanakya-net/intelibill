import { HttpErrorResponse } from '@angular/common/http';
import type { InventoryInboundDraftRow } from '../../../core/storage/inventory-draft-indexeddb.service';
import { downloadBlob, openPdfBlobInNewTab } from '../../../shared/utils/blob-download.util';
import type { BarcodeLabelPrintCandidate } from '../components/barcode-label-print-dialog.component';
import type {
  AddInventoryBatchFailedRow,
  AddInventoryBatchResponse,
  AddInventoryBatchRowRequest,
  AddInventoryBatchSucceededRow,
} from '../services/inventory.models';

export function buildSaveSummary(
  requestedCount: number,
  succeeded: readonly AddInventoryBatchSucceededRow[],
  failed: readonly AddInventoryBatchFailedRow[],
): AddInventoryBatchResponse {
  return {
    requestedCount,
    successCount: succeeded.length,
    failedCount: failed.length,
    succeeded,
    failed,
  };
}

export function mapRowsToRequest(
  rows: readonly InventoryInboundDraftRow[],
): readonly AddInventoryBatchRowRequest[] {
  return rows.map((row) => ({
    clientRowId: row.clientRowId,
    itemName: row.itemName,
    barcode: row.barcode,
    itemDescription: row.itemDescription,
    hsnCode: row.hsnCode,
    uom: row.uom,
    batchNumber: row.batchNumber,
    quantity: row.quantity,
    totalPurchaseCost: row.totalPurchaseCost,
    mrp: row.mrp,
    salesPrice: row.salesPrice,
    taxRatePercent: row.taxRatePercent,
    taxIncluded: row.taxIncluded,
    // Rows are always sent with their own purchase mode. Only a submission frozen by an earlier
    // release can lack it; that release sent the sales mode, so its resend repeats it unchanged.
    // `purchaseTaxModeConfirmed` is draft bookkeeping and is deliberately not sent.
    purchaseTaxIncluded: row.purchaseTaxIncluded ?? row.taxIncluded,
    expiryDate: row.expiryDate,
    manufacturingDate: row.manufacturingDate,
    supplierId: row.supplierId,
    referenceNumber: row.referenceNumber,
    notes: row.notes,
    performedAt: row.performedAt,
  }));
}

export function mapSuccessfulRowsToPrintCandidates(
  rows: readonly AddInventoryBatchSucceededRow[],
): readonly BarcodeLabelPrintCandidate[] {
  return rows.map((row) => ({
    itemId: row.result.itemId,
    itemName: row.result.itemName,
    barcode: row.result.barcode,
    inventoryBatchId: row.result.inventoryBatchId,
    quantity: row.result.batchQuantity,
  }));
}

export function openOrDownloadLabelBlob(blob: Blob): void {
  try {
    openPdfBlobInNewTab(blob);
  } catch {
    downloadBlob(blob, 'barcode-labels.pdf');
  }
}

export function extractApiErrors(error: unknown): readonly Record<string, unknown>[] {
  if (!error || typeof error !== 'object') return [];
  const candidate = (error as { error?: unknown }).error;
  if (!candidate || typeof candidate !== 'object') return [];
  const rawErrors = (candidate as { errors?: unknown }).errors;
  return Array.isArray(rawErrors)
    ? rawErrors.filter(
        (entry): entry is Record<string, unknown> => !!entry && typeof entry === 'object',
      )
    : [];
}

export function getErrorCode(apiError: Record<string, unknown>): string {
  const code = apiError['code'] ?? apiError['Code'];
  return typeof code === 'string' ? code : '';
}

export function getErrorDescription(apiError: Record<string, unknown>): string {
  const description = apiError['description'] ?? apiError['Description'];
  return typeof description === 'string' ? description : '';
}

/** Only a first-request validation response can return frozen rows to editing. */
export function canEditInterruptedSave(
  error: unknown,
  recovering: boolean,
  succeeded: readonly AddInventoryBatchSucceededRow[],
  failed: readonly AddInventoryBatchFailedRow[],
): boolean {
  return !recovering && succeeded.length === 0 && failed.length === 0 &&
    error instanceof HttpErrorResponse && error.status === 400;
}
