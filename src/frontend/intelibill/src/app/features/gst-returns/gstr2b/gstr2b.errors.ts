const codes = [
  'UploadInvalid', 'UnsupportedFormat', 'UnreadableDocument', 'RecipientGstinMismatch', 'PeriodMismatch',
  'ShopNotRegistered', 'InvalidDocuments', 'TooManyDocuments', 'NotImported', 'CaseNotFound', 'CaseVersionConflict',
  'CaseAlreadyResolved', 'ActionNotAllowed', 'UnknownAction', 'ReasonRequired', 'BillNotFound', 'BillSupplierMismatch',
  'BillAlreadyPaired', 'BillNotNew', 'LineNotInCurrentImport', 'IneligibilityReasonRequired', 'StatementSchemaInvalid',
  'StatementPeriodMismatch', 'DocumentLimitExceeded', 'InvalidStatementDocuments', 'BillKindMismatch',
  'ReadFilterInvalid', 'ExportInvalid', 'ReportingMonthOpen', 'BooksLimitExceeded', 'SubjectAlreadyReviewed',
];

export const GSTR2B_ERROR_CODES: Readonly<Record<string, string>> = {
  ...Object.fromEntries(codes.map((code) => [`Gstr2b.${code}`, `apiErrors.gstr2b.${code}`])),
  'GstReturn.AlreadyFiled': 'apiErrors.gstr2b.Filed',
};
