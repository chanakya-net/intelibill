import { Injectable } from '@angular/core';

export interface LocalizedFieldError {
  readonly field: string;
  readonly messageKey: string;
  readonly params: Readonly<Record<string, string | number>>;
}

export interface AffectedSaleItem {
  readonly lineNumber: number;
  readonly itemName: string;
  readonly barcode: string;
}

export interface LocalizedError {
  readonly messageKey: string;
  readonly params: Readonly<Record<string, string | number>>;
  readonly fieldErrors: readonly LocalizedFieldError[];
  readonly affectedItems?: readonly AffectedSaleItem[];
  readonly correlationId?: string;
}

export interface ApiErrorContext {
  readonly fallbackKey: string;
  readonly codeMap?: Readonly<Record<string, string>>;
  readonly fieldMap?: Readonly<Record<string, string>>;
}

export const PARTY_CREATION_ERROR_KEYS: Readonly<Record<string, string>> = {
  'Shop.GstLookupExpired': 'shops.createGst.expired',
  'Party.CounterpartRegistrationUnsupported': 'parties.createGst.counterpartUnsupported',
  'Supplier.AddressRequired': 'parties.createGst.addressRequired',
  'Supplier.CityRequired': 'parties.createGst.cityRequired',
  'Supplier.PinRequired': 'parties.createGst.pinRequired',
  'Customer.PhoneNumberRequired': 'parties.createGst.phoneRequired',
};

export const SUPPLIER_GST_ERROR_KEYS: Readonly<Record<string, string>> = {
  'Supplier.GstinInvalid': 'errors.suppliers.gstinInvalid',
  'Supplier.GstinRequired': 'errors.suppliers.gstinRequired',
  'Supplier.GstinNotAllowed': 'errors.suppliers.gstinNotAllowed',
  'Supplier.StateRequired': 'errors.suppliers.stateRequired',
  'Supplier.StateCodeInvalid': 'errors.suppliers.stateCodeInvalid',
  'Supplier.GstinStateMismatch': 'errors.suppliers.gstinStateMismatch',
  'Supplier.GstinAlreadyUsed': 'errors.suppliers.gstinAlreadyUsed',
  'Supplier.PanInvalid': 'errors.suppliers.panInvalid',
  'Supplier.PanGstinMismatch': 'errors.suppliers.panGstinMismatch',
  'Supplier.PanNotAllowed': 'errors.suppliers.panNotAllowed',
  'Supplier.OverseasStateInvalid': 'errors.suppliers.overseasStateInvalid',
  'Supplier.RegistrationTypeInvalid': 'errors.suppliers.registrationTypeInvalid',
  'Supplier.LegalNameTooLong': 'errors.suppliers.legalNameTooLong',
};

const COMMON_CODES: Readonly<Record<string, string>> = {
  ...SUPPLIER_GST_ERROR_KEYS,
  'SupplierBill.DuplicateDocument': 'supplierBills.errors.duplicate',
  'SupplierBill.LotAlreadyBilled': 'supplierBills.errors.lotUnavailable',
  'SupplierBill.LotNotFound': 'supplierBills.errors.lotUnavailable',
  'SupplierBill.LotOnBill': 'supplierBills.errors.lotOnBill',
  'SupplierBill.LotSupplierMismatch': 'supplierBills.errors.lotSupplierMismatch',
  'SupplierBill.LotPayableBasisMismatch': 'supplierBills.errors.lotPayableBasisMismatch',
  'SupplierBill.NotFound': 'supplierBills.errors.notFound',
  'SupplierBill.HasAllocations': 'supplierBills.errors.hasAllocations',
  'SupplierBill.HasLinkedNotes': 'supplierBills.errors.hasLinkedNotes',
  'SupplierBill.ReturnCreditCannotVoid': 'supplierBills.errors.returnCreditCannotVoid',
  'Expense.GstAmountMismatch': 'expenseGst.amountMismatch',
  'Expense.GstNotAllowedForTreatment': 'expenseGst.treatmentHint',
  'Expense.GstDetailInvalid': 'expenseGst.detailsInvalid',
  'Expense.GstBillDuplicate': 'supplierBills.errors.duplicate',
  'Expense.GstAmountOutOfRange': 'expenseGst.amountOutOfRange',
  'Expense.InvalidTreatment': 'expenses.errors.treatmentInvalid',
  'Till.SettlementEvidenceInvalid': 'tills.settlementEvidenceInvalid',
  'SupplierBill.TotalMismatch': 'supplierBills.errors.totalMismatch',
  'SupplierBill.PlaceOfSupplyMismatch': 'supplierBills.errors.placeOfSupplyMismatch',
  'SupplierBill.ListInvalid': 'apiErrors.invalidRequest',
  'SupplierBill.Forbidden': 'apiErrors.unauthorized',
  'SupplierBill.VoidForbidden': 'apiErrors.unauthorized',
  'SupplierBill.AlreadyVoided': 'apiErrors.conflict',
  'SupplierBill.DocumentNumberInvalid': 'apiErrors.validationFailed',
  'SupplierBill.DocumentDateInvalid': 'apiErrors.validationFailed',
  'SupplierBill.LineInvalid': 'apiErrors.validationFailed',
  'SupplierBill.LinesInvalid': 'apiErrors.validationFailed',
  'SupplierBill.RateInvalid': 'apiErrors.validationFailed',
  'SupplierBill.TaxOverrideOutOfTolerance': 'apiErrors.validationFailed',
  'SupplierBill.TaxComponentsInvalid': 'apiErrors.validationFailed',
  'SupplierBill.ExternalSelfInvoiceInvalid': 'apiErrors.validationFailed',
  'Validation.Failed': 'apiErrors.validationFailed',
  'Request.Invalid': 'apiErrors.invalidRequest',
  'Auth.Unauthorized': 'apiErrors.unauthorized',
  'Concurrency.Conflict': 'apiErrors.conflict',
  'Internal.Unexpected': 'apiErrors.unexpected',
  'Operation.PayloadMismatch': 'apiErrors.payloadMismatch',
  'PostingPeriod.Closed': 'apiErrors.postingPeriodClosed',
  'PostingPeriod.Busy': 'apiErrors.postingPeriodBusy',
  'PostingPeriod.NotEnded': 'apiErrors.postingPeriodNotEnded',
  'TallySettings.CompanyNameTooLong': 'apiErrors.tallyCompanyNameTooLong',
  'TallySettings.CompanyNameInvalid': 'apiErrors.tallyCompanyNameInvalid',
  'TallySettings.VersionConflict': 'apiErrors.tallyVersionConflict',
  'GstFilingProfile.RegularRegimeRequired': 'errors.gstFilingProfile.regularRegimeRequired',
  'GstFilingProfile.FrequencyRequired': 'errors.gstFilingProfile.frequencyRequired',
  'GstFilingProfile.TurnoverBandRequired': 'errors.gstFilingProfile.turnoverBandRequired',
  'GstFilingProfile.EffectiveFromNotMonthStart':
    'errors.gstFilingProfile.effectiveFromNotMonthStart',
  'GstFilingProfile.QuarterlyRequiresSmallTurnover':
    'errors.gstFilingProfile.quarterlyRequiresSmallTurnover',
  'GstFilingProfile.FrequencyChangeNotAtQuarterStart':
    'errors.gstFilingProfile.frequencyChangeNotAtQuarterStart',
  'GstFilingProfile.TurnoverBandChangeNotAtYearStart':
    'errors.gstFilingProfile.turnoverBandChangeNotAtYearStart',
  'GstFilingProfile.EffectiveFromBeforeRegistration':
    'errors.gstFilingProfile.effectiveFromBeforeRegistration',
  'GstFilingProfile.EffectiveFromTooFarAhead': 'errors.gstFilingProfile.effectiveFromTooFarAhead',
  'GstFilingProfile.EffectiveFromBeforeGst': 'errors.gstFilingProfile.effectiveFromBeforeGst',
  'GstFilingProfile.EffectiveFromCoversLockedReturn':
    'errors.gstFilingProfile.effectiveFromCoversLockedReturn',
  'GstFilingProfile.ReasonRequired': 'errors.gstFilingProfile.reasonRequired',
  'GstFilingProfile.Unchanged': 'errors.gstFilingProfile.unchanged',
  'GstFilingProfile.RevisionConflict': 'errors.gstFilingProfile.revisionConflict',
  'GstFilingProfile.RegistrationDateInFuture': 'errors.gstFilingProfile.registrationDateInFuture',
  'GstFilingProfile.RegistrationDateInvalid': 'errors.gstFilingProfile.registrationDateInvalid',
  'GstFilingProfile.RegistrationDateNotApplicable':
    'errors.gstFilingProfile.registrationDateNotApplicable',
  'Invoice.SupplyClassRequired': 'errors.invoice.supplyClassRequired',
  'Invoice.SupplyClassRateMismatch': 'errors.invoice.supplyClassRateMismatch',
  'Invoice.CreditNoteSeriesRegisteredToAnotherShop':
    'errors.invoice.creditNoteSeriesRegisteredToAnotherShop',
  'Sale.HsnCodeMismatch': 'errors.sale.hsnCodeMismatch',
  'Item.SupplyClassInvalid': 'errors.item.supplyClassInvalid',
  'Item.SupplyClassRateMismatch': 'errors.invoice.supplyClassRateMismatch',
  'Item.HsnCodeInvalid': 'errors.item.hsnCodeInvalid',
  'Service.SupplyClassInvalid': 'errors.service.supplyClassInvalid',
  'Service.SupplyClassRateMismatch': 'errors.invoice.supplyClassRateMismatch',
  'GstLedger.PeriodInvalid': 'apiErrors.gstLedgerPeriodInvalid',
  'GstLedger.BackfillConflict': 'apiErrors.gstLedgerBackfillConflict',
  'GstCreditNote.TimeLimitExpired': 'apiErrors.gstCreditNoteTimeLimitExpired',
  'GstCreditNote.OriginalPeriodClosed': 'apiErrors.gstCreditNoteOriginalPeriodClosed',
  'GstCreditNote.NotFound': 'apiErrors.gstCreditNoteNotFound',
  'Sale.CreditNoteAlreadyIssued': 'apiErrors.saleCreditNoteAlreadyIssued',
  'Sale.CreditNoteDoesNotMatchReturn': 'apiErrors.saleCreditNoteDoesNotMatchReturn',
  'Invoice.SeriesNatureConflict': 'apiErrors.invoiceSeriesNatureConflict',
  'TaxProfile.CreditNoteSeriesCodeInvalid': 'apiErrors.taxProfileCreditNoteSeriesInvalid',
  'TaxProfile.SeriesCodesMustDiffer': 'apiErrors.taxProfileSeriesCodesMustDiffer',
  'GstReturn.OwnerRequired': 'apiErrors.gstReturnOwnerRequired',
  'GstReturn.OwnerOrManagerRequired': 'apiErrors.gstReturnOwnerOrManagerRequired',
  'GstReturn.PeriodInvalid': 'apiErrors.gstReturnPeriodInvalid',
  'GstReturn.ReturnTypeInvalid': 'apiErrors.gstReturnReturnTypeInvalid',
  'GstReturn.NotApplicable': 'apiErrors.gstReturnNotApplicable',
  'GstReturn.FiguresUnavailable': 'apiErrors.gstReturnFiguresUnavailable',
  'GstReturn.Busy': 'apiErrors.gstReturnBusy',
  'GstReturn.DocumentInFiledReturn': 'apiErrors.gstReturnDocumentInFiledReturn',
  'GstReturn.PostingMonthFiled': 'apiErrors.gstReturnPostingMonthFiled',
  'GstReturn.OperationKeyRequired': 'apiErrors.gstReturnOperationKeyRequired',
  'GstReturn.AlreadyFiled': 'apiErrors.gstReturnAlreadyFiled',
  'GstReturn.PeriodNotEnded': 'apiErrors.gstReturnPeriodNotEnded',
  'GstReturn.NotPrepared': 'apiErrors.gstReturnNotPrepared',
  'GstReturn.FiguresChanged': 'apiErrors.gstReturnFiguresChanged',
  'GstReturn.ArnInvalid': 'apiErrors.gstReturnArnInvalid',
  'GstReturn.FiledOnInvalid': 'apiErrors.gstReturnFiledOnInvalid',
  'GstReturn.Gstr1BlockingIssues': 'apiErrors.gstReturnGstr1BlockingIssues',
  'GstReturn.PeriodTooLong': 'apiErrors.gstReturnPeriodTooLong',
  'GstReturn.NotRegularTaxpayer': 'apiErrors.gstReturnNotRegularTaxpayer',
  'Export.ReadLimitExceeded': 'apiErrors.exportReadLimitExceeded',
  'Export.RowLimitExceeded': 'apiErrors.exportRowLimitExceeded',
  'Export.UnsupportedFormat': 'apiErrors.exportUnsupportedFormat',
  'Export.InvalidDateRange': 'apiErrors.exportInvalidDateRange',
  'Export.DateRangeTooLong': 'apiErrors.exportDateRangeTooLong',
  'Export.UserIsNotOwnerOrManager': 'apiErrors.unauthorized',
  'ExportJob.NotFound': 'apiErrors.exportJobNotFound',
  'ExportJob.NotReady': 'apiErrors.exportJobNotReady',
  'ExportJob.Expired': 'apiErrors.exportJobExpired',
  'ExportJob.FileMissing': 'apiErrors.exportJobFileMissing',
  'ExportJob.UnsupportedKind': 'apiErrors.exportJobUnsupportedKind',
  'ExportJob.InvalidParameters': 'apiErrors.exportJobInvalidParameters',
  'ExportJob.OperationKeyRequired': 'apiErrors.exportJobOperationKeyRequired',
  'ExportJob.OperationKeyConflict': 'apiErrors.exportJobOperationKeyConflict',
  'ExportJob.ActiveJobLimitReached': 'apiErrors.exportJobActiveJobLimitReached',
  'ExportJob.ExecutionFailed': 'apiErrors.exportJobExecutionFailed',
  'ExportJob.RequesterNoLongerAuthorised': 'apiErrors.exportJobRequesterNoLongerAuthorised',
  'Audit.WindowExceeded': 'apiErrors.auditWindowExceeded',
  'Audit.SearchRangeTooLarge': 'apiErrors.auditSearchRangeTooLarge',
  'Audit.RecordingUnavailable': 'apiErrors.auditRecordingUnavailable',
  'Audit.OwnerOnly': 'apiErrors.auditOwnerOnly',
  'Audit.InvalidCursor': 'apiErrors.auditInvalidCursor',
  'Audit.InvalidDateRange': 'apiErrors.auditInvalidDateRange',
  'Audit.ArchiveNotConfigured': 'apiErrors.auditArchiveNotConfigured',
};

const SAFE_REFERENCE = /^[A-Za-z0-9._:-]{1,128}$/;

function record(value: unknown): Record<string, unknown> | null {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

function mapped(
  map: Readonly<Record<string, string>> | undefined,
  key: unknown,
): string | undefined {
  return typeof key === 'string' && map && Object.hasOwn(map, key) ? map[key] : undefined;
}

@Injectable({ providedIn: 'root' })
export class ApiErrorMessageService {
  resolve(problem: unknown, context: ApiErrorContext): LocalizedError {
    const wrapper = record(problem);
    const body = record(wrapper?.['error']) ?? wrapper;
    const code = body?.['code'];
    const title = body?.['title'];
    const hasCode = typeof code === 'string' && code.trim().length > 0;
    const localizedMessageKey = () => hasCode
      ? (mapped(context.codeMap, code) ?? mapped(COMMON_CODES, code) ?? context.fallbackKey)
      : (mapped(context.codeMap, title) ??
        mapped(COMMON_CODES, title) ??
        this.transportKey(wrapper) ??
        context.fallbackKey);
    const messageKey = localizedMessageKey();

    const fieldErrors = this.fields(body?.['errors'], context);
    const affectedItems = this.affectedItems(body?.['affectedItems']);
    const reference =
      this.readCorrelationId(body, wrapper);
    const correlationId =
      typeof reference === 'string' && SAFE_REFERENCE.test(reference) ? reference : undefined;

    return {
      messageKey,
      params: {},
      fieldErrors,
      ...(affectedItems.length > 0 ? { affectedItems } : {}),
      ...(correlationId ? { correlationId } : {}),
    };
  }

  private readCorrelationId(body: Record<string, unknown> | null, wrapper: Record<string, unknown> | null) {
    return body?.['traceId'] ??
      body?.['correlationId'] ??
      wrapper?.['traceId'] ??
      wrapper?.['correlationId'];
  }

  private transportKey(wrapper: Record<string, unknown> | null): string | undefined {
    if (!wrapper || !Object.hasOwn(wrapper, 'status')) return undefined;
    if (wrapper['status'] === 0) return 'apiErrors.networkUnavailable';
    if (wrapper['status'] === 408) return 'apiErrors.requestTimedOut';
    if (wrapper['status'] === 503) return 'apiErrors.serviceUnavailable';
    return undefined;
  }

  private fields(value: unknown, context: ApiErrorContext): LocalizedFieldError[] {
    if (!context.fieldMap) return [];
    const paths = Array.isArray(value)
      ? value.map((entry: unknown) => record(entry)?.['code'])
      : Object.keys(record(value) ?? {});
    const seen = new Set<string>();
    const result: LocalizedFieldError[] = [];
    for (const path of paths) {
      const field = mapped(context.fieldMap, path);
      if (!field || seen.has(field)) continue;
      seen.add(field);
      result.push({ field, messageKey: 'apiErrors.invalidField', params: {} });
    }
    return result;
  }

  private affectedItems(value: unknown): AffectedSaleItem[] {
    if (!Array.isArray(value)) return [];
    const items: AffectedSaleItem[] = [];
    for (const entry of value) {
      const obj = record(entry);
      const lineNumber = obj?.['lineNumber'];
      const itemName = obj?.['itemName'];
      const barcode = obj?.['barcode'];
      if (
        typeof lineNumber === 'number' &&
        Number.isInteger(lineNumber) &&
        lineNumber > 0 &&
        typeof itemName === 'string' &&
        itemName.trim().length > 0
      ) {
        items.push({
          lineNumber,
          itemName: itemName.trim(),
          barcode: typeof barcode === 'string' ? barcode.trim() : '',
        });
      }
    }
    return items;
  }
}
