import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';

import { ApiErrorMessageService } from './api-error-message.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ApiErrorMessageService', () => {
  const context = {
    fallbackKey: 'sales.failed',
    codeMap: { 'Sale.StockChanged': 'sales.stockChanged' },
    fieldMap: { 'customer.name': 'customerName', quantity: 'quantity' },
  };

  function resolve(problem: unknown) {
    return TestBed.inject(ApiErrorMessageService).resolve(problem, context);
  }

  it('prefers a known code over an untrusted title and caller mappings over common mappings', () => {
    expect(resolve({ error: { code: 'Sale.StockChanged', title: '<b>bad</b>' } }).messageKey).toBe(
      'sales.stockChanged',
    );
    expect(resolve({ code: 'Validation.Failed', title: '<b>bad</b>' }).messageKey).toBe(
      'apiErrors.validationFailed',
    );
  });

  it('accepts only an allowlisted legacy title', () => {
    expect(resolve({ title: 'Operation.PayloadMismatch' }).messageKey).toBe(
      'apiErrors.payloadMismatch',
    );
    expect(resolve({ title: 'Operation.PayloadMismatch<script>' }).messageKey).toBe('sales.failed');
  });

  it('does not let a title override an unknown nonempty code', () => {
    expect(resolve({ code: 'Sale.Unknown', title: 'Validation.Failed' }).messageKey).toBe(
      'sales.failed',
    );
    expect(resolve({ status: 503, error: { code: 'Sale.Unknown' } }).messageKey).toBe(
      'sales.failed',
    );
  });

  it('uses safe transport fallbacks without trusting transport messages', () => {
    expect(resolve({ status: 0, message: '<script>bad</script>' }).messageKey).toBe(
      'apiErrors.networkUnavailable',
    );
    expect(resolve({ status: 503, error: { title: 'raw error' } }).messageKey).toBe(
      'apiErrors.serviceUnavailable',
    );
  });

  it('drops arbitrary prose and handles missing or non-object bodies', () => {
    for (const problem of [
      null,
      42,
      'bad',
      { detail: '<script>bad</script>', description: 'bad', message: 'bad', title: 'bad' },
    ]) {
      expect(resolve(problem)).toEqual({ messageKey: 'sales.failed', params: {}, fieldErrors: [] });
    }
  });

  it('resolves only mapped fields from dictionary errors without using descriptions', () => {
    expect(
      resolve({ errors: { 'customer.name': ['<img>'], unknown: ['bad'], quantity: ['bad'] } })
        .fieldErrors,
    ).toEqual([
      { field: 'customerName', messageKey: 'apiErrors.invalidField', params: {} },
      { field: 'quantity', messageKey: 'apiErrors.invalidField', params: {} },
    ]);
  });

  it('resolves recognized array code paths and ignores unknown descriptions', () => {
    expect(
      resolve({
        errors: [
          { code: 'quantity', description: '<img>' },
          { code: 'unknown', description: 'bad' },
        ],
      }).fieldErrors,
    ).toEqual([{ field: 'quantity', messageKey: 'apiErrors.invalidField', params: {} }]);
  });

  it('exposes only bounded safe trace identifiers', () => {
    expect(resolve({ error: { traceId: 'abc._:-123' } }).correlationId).toBe('abc._:-123');
    for (const traceId of ['', 'unsafe <script>', 'x'.repeat(129), 123]) {
      expect(resolve({ traceId }).correlationId).toBeUndefined();
    }
  });

  it('leaves the source problem and context unchanged', () => {
    const problem = Object.freeze({ errors: Object.freeze({ quantity: Object.freeze(['raw']) }) });
    const before = JSON.stringify(problem);
    resolve(problem);
    expect(JSON.stringify(problem)).toBe(before);
  });

  it('extracts valid affectedItems and drops malformed entries', () => {
    const resolved = resolve({
      error: {
        title: 'Invoice.HsnRequired',
        affectedItems: [
          { lineNumber: 2, itemName: ' Sample No HSN ', barcode: ' IB-000003 ' },
          { lineNumber: 0, itemName: 'Invalid Line', barcode: 'X' },
          { lineNumber: 4, itemName: '', barcode: 'Y' },
          'bad',
        ],
      },
    });
    expect(resolved.affectedItems).toEqual([
      { lineNumber: 2, itemName: 'Sample No HSN', barcode: 'IB-000003' },
    ]);
  });

  it.each([
    ['GstLedger.PeriodInvalid', 'apiErrors.gstLedgerPeriodInvalid'],
    ['GstLedger.BackfillConflict', 'apiErrors.gstLedgerBackfillConflict'],
    ['GstCreditNote.TimeLimitExpired', 'apiErrors.gstCreditNoteTimeLimitExpired'],
    ['GstCreditNote.OriginalPeriodClosed', 'apiErrors.gstCreditNoteOriginalPeriodClosed'],
    ['GstCreditNote.NotFound', 'apiErrors.gstCreditNoteNotFound'],
    ['Sale.CreditNoteAlreadyIssued', 'apiErrors.saleCreditNoteAlreadyIssued'],
    ['Sale.CreditNoteDoesNotMatchReturn', 'apiErrors.saleCreditNoteDoesNotMatchReturn'],
    ['Invoice.SeriesNatureConflict', 'apiErrors.invoiceSeriesNatureConflict'],
    ['TaxProfile.CreditNoteSeriesCodeInvalid', 'apiErrors.taxProfileCreditNoteSeriesInvalid'],
    ['TaxProfile.SeriesCodesMustDiffer', 'apiErrors.taxProfileSeriesCodesMustDiffer'],
    ['GstReturn.OwnerRequired', 'apiErrors.gstReturnOwnerRequired'],
    ['GstReturn.OwnerOrManagerRequired', 'apiErrors.gstReturnOwnerOrManagerRequired'],
    ['GstReturn.PeriodInvalid', 'apiErrors.gstReturnPeriodInvalid'],
    ['GstReturn.ReturnTypeInvalid', 'apiErrors.gstReturnReturnTypeInvalid'],
    ['GstReturn.NotApplicable', 'apiErrors.gstReturnNotApplicable'],
    ['GstReturn.FiguresUnavailable', 'apiErrors.gstReturnFiguresUnavailable'],
    ['GstReturn.Busy', 'apiErrors.gstReturnBusy'],
    ['GstReturn.DocumentInFiledReturn', 'apiErrors.gstReturnDocumentInFiledReturn'],
    ['GstReturn.PostingMonthFiled', 'apiErrors.gstReturnPostingMonthFiled'],
    ['GstReturn.OperationKeyRequired', 'apiErrors.gstReturnOperationKeyRequired'],
    ['GstReturn.AlreadyFiled', 'apiErrors.gstReturnAlreadyFiled'],
    ['GstReturn.PeriodNotEnded', 'apiErrors.gstReturnPeriodNotEnded'],
    ['GstReturn.NotPrepared', 'apiErrors.gstReturnNotPrepared'],
    ['GstReturn.FiguresChanged', 'apiErrors.gstReturnFiguresChanged'],
    ['GstReturn.ArnInvalid', 'apiErrors.gstReturnArnInvalid'],
    ['GstReturn.FiledOnInvalid', 'apiErrors.gstReturnFiledOnInvalid'],
    ['GstReturn.Gstr1BlockingIssues', 'apiErrors.gstReturnGstr1BlockingIssues'],
    ['GstReturn.PeriodTooLong', 'apiErrors.gstReturnPeriodTooLong'],
    ['GstReturn.NotRegularTaxpayer', 'apiErrors.gstReturnNotRegularTaxpayer'],
    ['Export.ReadLimitExceeded', 'apiErrors.exportReadLimitExceeded'],
    ['Export.RowLimitExceeded', 'apiErrors.exportRowLimitExceeded'],
    ['Export.UnsupportedFormat', 'apiErrors.exportUnsupportedFormat'],
  ])('maps GST error code %s to %s', (code, expectedKey) => {
    expect(resolve({ error: { code } }).messageKey).toBe(expectedKey);
  });

  it.each([
    ['SupplierBill.HasAllocations', 'supplierBills.errors.hasAllocations'],
    ['SupplierBill.HasLinkedNotes', 'supplierBills.errors.hasLinkedNotes'],
    ['SupplierBill.ReturnCreditCannotVoid', 'supplierBills.errors.returnCreditCannotVoid'],
    ['SupplierBill.NotFound', 'supplierBills.errors.notFound'],
    ['SupplierBill.LotOnBill', 'supplierBills.errors.lotOnBill'],
    ['SupplierBill.LotSupplierMismatch', 'supplierBills.errors.lotSupplierMismatch'],
    ['SupplierBill.LotPayableBasisMismatch', 'supplierBills.errors.lotPayableBasisMismatch'],
    ['Expense.GstAmountOutOfRange', 'expenseGst.amountOutOfRange'],
    ['Expense.InvalidTreatment', 'expenses.errors.treatmentInvalid'],
    ['Till.SettlementEvidenceInvalid', 'tills.settlementEvidenceInvalid'],
    ['Export.InvalidDateRange', 'apiErrors.exportInvalidDateRange'],
    ['Export.DateRangeTooLong', 'apiErrors.exportDateRangeTooLong'],
    ['ExportJob.NotFound', 'apiErrors.exportJobNotFound'],
    ['ExportJob.NotReady', 'apiErrors.exportJobNotReady'],
    ['ExportJob.Expired', 'apiErrors.exportJobExpired'],
    ['ExportJob.FileMissing', 'apiErrors.exportJobFileMissing'],
    ['ExportJob.ActiveJobLimitReached', 'apiErrors.exportJobActiveJobLimitReached'],
    ['ExportJob.ExecutionFailed', 'apiErrors.exportJobExecutionFailed'],
    ['ExportJob.RequesterNoLongerAuthorised', 'apiErrors.exportJobRequesterNoLongerAuthorised'],
    ['Audit.WindowExceeded', 'apiErrors.auditWindowExceeded'],
    ['Audit.SearchRangeTooLarge', 'apiErrors.auditSearchRangeTooLarge'],
    ['Audit.RecordingUnavailable', 'apiErrors.auditRecordingUnavailable'],
    ['Audit.OwnerOnly', 'apiErrors.auditOwnerOnly'],
    ['Audit.InvalidCursor', 'apiErrors.auditInvalidCursor'],
    ['Audit.InvalidDateRange', 'apiErrors.auditInvalidDateRange'],
    ['Audit.ArchiveNotConfigured', 'apiErrors.auditArchiveNotConfigured'],
  ])('maps purchase, expense, till and export code %s to %s', (code, expectedKey) => {
    expect(resolve({ error: { code } }).messageKey).toBe(expectedKey);
  });
});
