const ROLE_VALUE_SET = new Set<string>(['Owner', 'Manager', 'Staff']);

export const KNOWN_AUDIT_FIELD_VALUES: readonly string[] = [
  'AboveFiveCrore',
  'Accepted',
  'AccountsOnly',
  'AcknowledgeVariance',
  'ActivationSweep',
  'Active',
  'Applied',
  'ArithmeticConflict',
  'AuditSearch',
  'AutoResolved',
  'BankTransfer',
  'BatchPercentage',
  'BillOfEntry',
  'BillOfSupply',
  'Block',
  'BookNewBill',
  'ByRate',
  'Cancelled',
  'CapitalOrOtherExcluded',
  'Card',
  'Cash',
  'CashLedger',
  'Cheque',
  'Closed',
  'Completed',
  'Composition',
  'Credit',
  'CreditAccepted',
  'CreditNote',
  'Current',
  'Customer',
  'CustomerAccount',
  'CustomerVariance',
  'Damaged',
  'DebitNote',
  'Decrease',
  'Defer',
  'DiscountVariance',
  'Draft',
  'DuplicateClaim',
  'DuplicateIn2B',
  'Enforced',
  'EntitlementSnapshot',
  'Escalate',
  'Escalated',
  'ExcludeRecoverableGst',
  'Exempt',
  'Expired',
  'ExpiryReview',
  'ExportJob',
  'Failed',
  'Filed',
  'FlagSupplier',
  'FoundStock',
  'FullyRedeemed',
  'GoodsNotReceived',
  'Grace',
  'GstOutwardGaps',
  'Gstr1',
  'Gstr1Summary',
  'Gstr2b',
  'Gstr2bSummary',
  'Gstr3b',
  'Gstr3bWorksheet',
  'GstinMismatch',
  'Iff',
  'Ignore',
  'Increase',
  'InventoryCostBasis',
  'Invoice',
  'InvoiceConflict',
  'IsdDocument',
  'IssueTimingReview',
  'Item',
  'ItemInvoice',
  'Json',
  'LicenseHistoryReview',
  'LinkExistingSale',
  'LinkStockCorrection',
  'LinkToBill',
  'MarkIneligible',
  'Matched',
  'MatchedWithDifference',
  'MissingLost',
  'Month',
  'Monthly',
  'NeedsReview',
  'NilRated',
  'NoCredit',
  'NonGst',
  'NotAttested',
  'NotDeclared',
  'NotOurInvoice',
  'Offline',
  'Online',
  'OnlyIn2B',
  'OnlyInBooks',
  'Open',
  'Operating',
  'Other',
  'OtherGain',
  'OtherLoss',
  'Overseas',
  'Paid',
  'PartiallyReceived',
  'PendingSupplierCredit',
  'PlaceOfSupply',
  'Placed',
  'Posted',
  'Prepared',
  'PricingVariance',
  'ProfitLoss',
  'ProvenanceReview',
  'PurchaseOrder',
  'Quarter',
  'Quarterly',
  'Queued',
  'RcmOffset',
  'ReceiptLots',
  'Received',
  'Reclaim',
  'ReconcileTillSale',
  'Recorded',
  'Recovery',
  'RecoveryReview',
  'Refund',
  'Regular',
  'Rejected',
  'Removed',
  'Reopened',
  'Resolved',
  'RetryHistoricalLease',
  'ReturnRestockCorrection',
  'Revoked',
  'Rule37NonPayment',
  'Rule42',
  'Rule43',
  'Running',
  'Sale',
  'SalePercentage',
  'SaleThresholdPercentage',
  'Sales',
  'Savings',
  'Section164',
  'Section175',
  'Sez',
  'ShopDefault',
  'Single',
  'Standalone',
  'StockCountCorrection',
  'StockVariance',
  'Stolen',
  'Superseded',
  'Supplier',
  'SupplierBill',
  'SupplierBills',
  'SupplierLedger',
  'SupplierPayableBasis',
  'SupplierReturnCredit',
  'SupplierSettlement',
  'Suspended',
  'Sync',
  'Tally',
  'TallyBatch',
  'TallyOpeningBalances',
  'TaxInclusiveAsRecorded',
  'Taxable',
  'TillReview',
  'Trial',
  'UPI',
  'Uin',
  'Unclassified',
  'Unregistered',
  'UpToFiveCrore',
  'ValidationConflict',
  'Voided',
  'WalkInDebtor',
  'Warn',
  'Xlsx',
  'boolFalse',
  'boolTrue',
];

const KNOWN_VALUE_SET = new Set<string>(KNOWN_AUDIT_FIELD_VALUES);

const BOOLEAN_FIELDS = new Set<string>([
  'BelowCostConfirmed',
  'DefaultTaxIncluded',
  'Enabled',
  'IsActive',
  'IsPreferred',
  'ShowOnStartup',
  'TaxIncluded',
  'awaitingReview',
  'expiryRequired',
  'isOverdue',
  'isOverride',
  'newTaxIncluded',
  'previousTaxIncluded',
  'provisionsPendingAccount',
  'reinstated',
  'reverseCharge',
  'viaOnboarding',
]);

const ROLE_FIELDS = new Set<string>(['Role', 'fromRole', 'invitedRole', 'role', 'toRole']);

const ENUM_VALUE_FIELDS = new Set<string>([
  'AccountType',
  'CreditPolicyMode',
  'EInvoiceStatus',
  'InventoryCostBasis',
  'InvoiceMode',
  'RegistrationType',
  'RuleType',
  'SalesLedgerMode',
  'Status',
  'SupplierPayableBasis',
  'SupplyClass',
  'TaxRegime',
  'WalkInHandling',
  'basis',
  'basisKind',
  'basisValue',
  'direction',
  'documentType',
  'exportKind',
  'filingFrequency',
  'fromStatus',
  'ineligibilityReason',
  'issueType',
  'method',
  'mode',
  'outcome',
  'partyType',
  'paymentMethod',
  'payoutDestination',
  'periodKind',
  'priorResolution',
  'reason',
  'report',
  'resolution',
  'returnType',
  'scope',
  'source',
  'sourceFormat',
  'state',
  'status',
  'targetType',
  'toStatus',
  'treatment',
  'trigger',
  'turnoverBand',
]);

const VALUE_ALIASES: Readonly<Record<string, string>> = {
  Upi: 'UPI',
};

const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export interface AuditSummaryPreviewItem {
  readonly key: string;
  readonly raw: string;
  readonly labelKey: string;
}

export function toAuditSummaryPreview(
  summary: Readonly<Record<string, string>> | undefined,
): readonly AuditSummaryPreviewItem[] {
  if (!summary) {
    return [];
  }

  const allEntries = Object.entries(summary).filter(([, value]) => Boolean(value.trim()));
  if (allEntries.length === 0) {
    return [];
  }

  const nonUuid = allEntries.filter(([, value]) => !UUID_PATTERN.test(value.trim()));
  const selected = (nonUuid.length > 0 ? nonUuid : allEntries).slice(0, 2);

  return selected.map(([key, value]) => ({
    key,
    raw: value,
    labelKey: auditValueKey(key, value),
  }));
}

export function auditValueKey(field: string, value: string | null | undefined): string {
  if (!value) {
    return '';
  }

  const trimmed = value.trim();
  if (!trimmed) {
    return '';
  }

  if (BOOLEAN_FIELDS.has(field)) {
    const normalized = trimmed.toLowerCase();
    if (normalized === 'true') {
      return 'audit.fieldValues.boolTrue';
    }
    if (normalized === 'false') {
      return 'audit.fieldValues.boolFalse';
    }
    return '';
  }

  if (ROLE_FIELDS.has(field) && ROLE_VALUE_SET.has(trimmed)) {
    return `audit.actorRoles.${trimmed}`;
  }

  if (!ENUM_VALUE_FIELDS.has(field)) {
    return '';
  }

  const canonical = VALUE_ALIASES[trimmed] ?? trimmed;
  return KNOWN_VALUE_SET.has(canonical) ? `audit.fieldValues.${canonical}` : '';
}
