import type {
  OfflineQueuedSaleRecord,
  OfflineSaleQueueStatus,
} from '../../../src/app/features/sales/services/offline-sale-core.types';
import type {
  ReconciliationCase,
  ReconciliationCaseSummary,
  RecoverySubmissionResult,
} from '../../../src/app/features/sales/services/offline-reconciliation.models';

export type ListState = 'ready' | 'loading' | 'empty' | 'error';

export const SHOP_ID = 'ui-audit-shop';
export const DEVICE_ID = 'ui-audit-console-device';
export const OWNER_ID = 'ui-audit-owner';
export const OTHER_CASHIER_ID = 'ui-audit-cashier-2';
export const LINKED_SALE_ID = '3f2a9c1e-5b7d-4e8f-9a0b-1c2d3e4f5a6b';

type QueuePayload = OfflineQueuedSaleRecord['payload'];
type LegacyPricing = Omit<QueuePayload['pricing'], 'calculationVersion' | 'totals'> & {
  readonly totals: Omit<QueuePayload['pricing']['totals'], 'subtotalBeforeDiscount'>;
};
type LegacyQueueRecord = Omit<OfflineQueuedSaleRecord, 'payload'> & {
  readonly payload: Omit<QueuePayload, 'pricing'> & { readonly pricing: LegacyPricing };
};
type ConsoleSubmission = Omit<NonNullable<ReconciliationCase['submission']>, 'leaseReservedAt' | 'leaseExpiresAt'>;
type ConsoleCase = Omit<ReconciliationCase, 'submission'> & { readonly submission: ConsoleSubmission | null };

export const LOCAL_RECORDS: readonly LegacyQueueRecord[] = [
  queuedRecord('own-failed', 'OFF-2026-27-VERY-LONG-OFFLINE-REFERENCE-0000000001', 'Failed', OWNER_ID),
  {
    ...queuedRecord('held', 'OFF-2026-27-0002', 'NeedsReview', OWNER_ID),
    errorCode: 'OfflineReconciliation.HistoricalLeaseReviewRequired',
    reviewCaseId: 'case-held',
  },
  queuedRecord('other-pending', 'OFF-2026-27-0003', 'Pending', OTHER_CASHIER_ID),
  queuedRecord('other-failed', 'OFF-2026-27-0004', 'Failed', OTHER_CASHIER_ID),
];

export const OPEN_CASES: readonly ReconciliationCaseSummary[] = [
  summary('case-held', 'OFF-2026-27-0002', 'IssueTimingReview', 'OfflineReconciliation.HistoricalLeaseReviewRequired'),
  summary('case-stock', 'OFF-2026-27-0005', 'StockVariance', 'offline_sync.stock_shortage'),
  summary('case-legacy', null, 'InvoiceConflict', 'Sale.IdempotencyConflict', { status: 'Escalated' }),
];
export const PAGE_TWO_CASES: readonly ReconciliationCaseSummary[] = [
  summary('case-page-two', 'OFF-PAGE-TWO-ONLY', 'PricingVariance', 'offline_sync.pricing_variance'),
];
export const RESOLVED_CASES: readonly ReconciliationCaseSummary[] = [
  summary('case-resolved', 'OFF-RESOLVED-ONLY', 'CustomerVariance', 'offline_sync.customer_changed', {
    status: 'Resolved',
    resolution: 'AcknowledgeVariance',
  }),
];

export function recoveryResult(): RecoverySubmissionResult {
  return {
    operationId: 'ui-audit-recovery',
    results: [
      {
        clientSaleId: 'own-failed',
        invoiceNumber: 'OFF-2026-27-0001',
        status: 'ReviewOpened',
        caseId: 'case-held',
        saleId: null,
        errors: []
      },
      {
        clientSaleId: 'other-pending',
        invoiceNumber: 'OFF-2026-27-0003',
        status: 'Rejected',
        caseId: null,
        saleId: null,
        errors: [{ code: 'Recovery.LeaseNotOwned', message: 'Lease not owned.' }],
      },
      {
        clientSaleId: 'other-failed',
        invoiceNumber: 'OFF-2026-27-0004',
        status: 'AlreadyPosted',
        caseId: null,
        saleId: 'sale-recovered-001',
        errors: []
      },
    ],
  };
}

export function summary(
  caseId: string,
  invoiceNumber: string | null,
  issueType: string,
  reasonCode: string,
  overrides: Partial<ReconciliationCaseSummary> = {},
): ReconciliationCaseSummary {
  return {
    caseId,
    version: 7,
    invoiceNumber,
    clientSaleId: `client-${caseId}`,
    deviceId: DEVICE_ID,
    issueType,
    status: 'Open',
    reasonCodes: [reasonCode],
    message: 'The invoice reached the server only after its invoice range expired, so an owner or manager must review it.',
    saleId: null,
    resolution: null,
    createdAt: '2026-11-02T09:00:00.000Z',
    createdBy: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
    resolvedAt: null,
    ...overrides,
  };
}

export function caseDetail(caseId: string, overrides: Partial<ReconciliationCase> = {}): ConsoleCase {
  const listed = [...OPEN_CASES, ...PAGE_TWO_CASES, ...RESOLVED_CASES].find((item) => item.caseId === caseId) ??
    summary(caseId, 'OFF-2026-27-0001', 'RecoveryReview', 'OfflineReconciliation.RecoveryReviewRequired');
  const isStock = caseId === 'case-stock';
  const isLegacy = caseId === 'case-legacy';
  return {
    ...listed,
    saleId: isStock ? 'sale-linked-001' : caseId === 'case-held' ? 'sale-linked-001' : null,
    itemId: isStock ? 'item-1' : null,
    inventoryBatchId: isStock ? 'batch-1' : null,
    printedQuantity: isStock ? 5 : null,
    availableQuantity: isStock ? 3 : null,
    consumedQuantity: isStock ? 3 : null,
    unresolvedQuantity: isStock ? 2 : null,
    resolutionReason: null,
    linkedOperationId: null,
    resolutionStockTransactionId: null,
    resolvedBy: null,
    submission: isLegacy ? null : submission(caseId, listed),
    availableActions: isLegacy ? ['Escalate'] : ['RetryHistoricalLease', 'LinkExistingSale', 'Escalate'],
    linkCandidates: isLegacy
      ? []
      : [
          {
            operationId: LINKED_SALE_ID,
            kind: 'Sale',
            label: listed.invoiceNumber ?? 'OFF-2026-27-0002',
            quantity: null,
            occurredAt: '2026-10-28T10:00:00.000Z',
          },
        ],
    events: [
      {
        action: 'Escalate',
        fromStatus: 'Open',
        toStatus: 'Escalated',
        actor: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
        reason: 'Asked the cashier for the paper copy before deciding.',
        linkedOperationId: null,
        occurredAt: '2026-11-02T10:00:00.000Z',
      },
    ],
    ...overrides,
  };
}

function queuedRecord(
  clientSaleId: string,
  invoiceNumber: string,
  status: OfflineSaleQueueStatus,
  issuedByUserId: string,
): LegacyQueueRecord {
  const soldAt = '2026-10-28T10:00:00.000Z';
  return {
    key: `${SHOP_ID}::${DEVICE_ID}::${clientSaleId}`,
    shopId: SHOP_ID,
    deviceId: DEVICE_ID,
    clientSaleId,
    idempotencyKey: `idem-${clientSaleId}`,
    invoiceNumber,
    soldAt,
    payload: {
      clientSaleId,
      idempotencyKey: `idem-${clientSaleId}`,
      shopId: SHOP_ID,
      deviceId: DEVICE_ID,
      invoiceNumber,
      soldAt,
      pricing: {
        lines: [],
        totals: { totalBeforeDiscount: 100, totalDiscount: 0, totalTax: 0, grandTotal: 100, paidAmount: 100, dueAmount: 0 },
      },
      paymentMethod: 1,
      customerId: null,
      customerName: null,
      customerPhone: null,
      issuedByUserId,
    },
    status,
    warnings: [],
    errorCode: status === 'Failed' ? 'offline_sync.request_failed' : null,
    errorMessage: null,
    serverSaleId: null,
    reviewCaseId: null,
    mismatches: [],
    createdAt: soldAt,
    updatedAt: soldAt,
    syncAttemptCount: status === 'Failed' ? 1 : 0,
    lastSyncAttemptAt: status === 'Failed' ? soldAt : null,
    syncAttempts: [],
  };
}

export function licenceHistoryReviewHistoryEvidence(
  retryEligible: boolean,
  linkEligible: boolean,
  hasStoredObservations: boolean,
): NonNullable<ReconciliationCase['licenceHistory']> {
  return {
    version: 1,
    currentReasonCode: retryEligible ? 'OfflineLicenceHistory.Supported' : 'OfflineLicenceHistory.EvidenceInvalid',
    currentSubreason: retryEligible ? 'Supported' : 'VerificationKeyUnavailable',
    retryEligible,
    linkEligible,
    hasStoredObservations,
    firstReceivedAt: '2027-02-01T12:00:00.000Z',
    claimedPermitId: 'permit-904-claimed',
    retainedPermitId: 'permit-904-claimed',
    claimedGrantId: 'grant-904-claimed',
    retainedGrantId: 'grant-904-claimed',
    claimedLeaseId: 'lease-904',
    originalLeaseId: 'lease-904',
    claimedSnapshotId: 'snapshot-904',
    claimedKeyId: 'key-2027-01',
    retainedKeyId: 'key-2027-01',
    permitNotBefore: '2027-01-31T12:00:00.000Z',
    permitValidUntil: '2027-01-31T13:00:00.000Z',
    sourceCompletionCutoff: '2027-01-31T13:00:00.000Z',
    observations: hasStoredObservations
      ? [
          {
            reasonCode: 'OfflineLicenceHistory.EvidenceInvalid',
            subreason: 'VerificationKeyUnavailable',
            observedAt: '2027-02-01T12:00:00.000Z',
            comparedField: 'keyId',
            windowStart: '2027-01-31T12:00:00.000Z',
            windowEnd: '2027-01-31T13:00:00.000Z',
            observedAccountRevision: 3,
            observedShopRevision: 4,
            sourceCompletionCutoff: '2027-01-31T13:00:00.000Z',
            competingSubmissionId: null,
          },
        ]
      : [],
  };
}

export function licenceHistoryReviewCaseDetail(
  caseId: string,
  overrides: Partial<ReconciliationCase> = {},
): ConsoleCase {
  return caseDetail(caseId, {
    invoiceNumber: 'A/2627/000904',
    issueType: 'LicenseHistoryReview',
    reasonCodes: ['OfflineLicenceHistory.EvidenceInvalid'],
    message: 'The original offline licence evidence could not be verified.',
    saleId: null,
    linkCandidates: [],
    events: [],
    submission: {
      submissionId: `sub-${caseId}`,
      source: 'Sync',
      claimedSoldAt: '2027-01-31T12:15:00.000Z',
      receivedAt: '2027-02-01T12:00:00.000Z',
      payloadHash: 'b'.repeat(64),
      originalLeaseId: 'lease-904',
      leaseReservedAt: '2027-01-31T12:00:00.000Z',
      leaseExpiresAt: '2027-02-07T12:00:00.000Z',
      submittedBy: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
      assertedIssuer: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
      originalIssuer: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
      recoveryOperationId: null,
      invoice: {
        invoiceNumber: overrides.invoiceNumber ?? 'A/2627/000904',
        soldAt: '2027-01-31T12:15:00.000Z',
        customerName: 'Walk-in customer',
        customerPhone: null,
        paymentMethod: 'Cash',
        subtotalBeforeDiscount: 200,
        totalDiscountAmount: 0,
        totalTaxAmount: 0,
        totalAmount: 200,
        paidAmount: 200,
        dueAmount: 0,
        lines: [
          {
            itemName: 'Historical Item',
            barcode: 'HIST-904',
            batchNumber: 'LOT-904',
            quantity: 1,
            salesPrice: 200,
            taxRatePercent: 0,
            taxAmount: 0,
            totalAmount: 200,
          },
        ],
      },
    },
    ...overrides,
  });
}

function submission(caseId: string, listed: ReconciliationCaseSummary): ConsoleSubmission {
  return {
    submissionId: `submission-${caseId}`,
    source: caseId === 'case-held' ? 'Sync' : 'Recovery',
    claimedSoldAt: '2026-10-28T10:00:00.000Z',
    receivedAt: '2026-11-02T09:00:00.000Z',
    payloadHash: 'a'.repeat(64),
    originalLeaseId: 'lease-1',
    submittedBy: { userId: 'former-member', displayName: '' },
    assertedIssuer: { userId: OTHER_CASHIER_ID, displayName: 'Ravi Cashier' },
    originalIssuer: null,
    recoveryOperationId: caseId === 'case-held' ? null : 'recovery-operation-0001',
    invoice: {
      invoiceNumber: listed.invoiceNumber ?? 'OFF-2026-27-0001',
      soldAt: '2026-10-28T10:00:00.000Z',
      customerName: 'Alexandria Cassandra Long Customer Name For Responsive Console Audits',
      customerPhone: '+919999999999',
      paymentMethod: 'UPI',
      subtotalBeforeDiscount: 400,
      totalDiscountAmount: 20,
      totalTaxAmount: 19,
      totalAmount: 399,
      paidAmount: 399,
      dueAmount: 0,
      lines: [
        {
          itemName: 'Masala chai with a very long localized catalogue name',
          barcode: 'CHAI-0001',
          batchNumber: 'BATCH-2026-0001',
          quantity: 5,
          salesPrice: 80,
          taxRatePercent: 5,
          taxAmount: 19,
          totalAmount: 399,
        },
      ],
    },
  };
}
