import type { WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';
import type { RefundIntakeItem } from '../payments/refunds/refund-intake-api.service';
import {
  sameAccess, sameInstant, type ApproveRefundCommand, type RefundApprovalPreview,
  type RefundApprovalReceipt, type RefundTreatment,
} from './refund-approval-api.service';

const BILLING_ROUTES: Readonly<Record<string, string>> = {
  payments: '/payments',
  review: '/payments/review',
  documents: '/payments/documents',
  refunds: '/payments/refunds',
  report: '/reports/money',
};

export function buildRefundBillingTabs(translate: (key: string) => string): readonly WorkspaceTabItem[] {
  return [
    { id: 'payments', label: translate('billingHub.tabs.payments') },
    { id: 'review', label: translate('billingHub.tabs.review') },
    { id: 'documents', label: translate('billingHub.tabs.documents') },
    { id: 'refunds', label: translate('billingHub.tabs.refunds') },
    { id: 'report', label: translate('billingHub.tabs.report') },
  ];
}

export function refundBillingTarget(tabId: string, account: string, order: string) {
  const queryParams: Record<string, string> = {};
  if (account) queryParams['account'] = account;
  if (order && tabId !== 'report') queryParams['order'] = order;
  return { route: BILLING_ROUTES[tabId] ?? '/payments/refunds', queryParams };
}

export function applyApprovalResult(
  item: RefundIntakeItem | null,
  result: RefundApprovalReceipt,
): RefundIntakeItem | null {
  if (item?.status !== 'Requested') {
    return item;
  }
  return {
    ...item,
    status: result.status,
    approvedAmountPaise: result.approvedAmountPaise,
    providerState: item.paymentSource === 'Online' ? 'Reserved' : 'Manual',
    accessDisposition: item.paymentSource === 'Online' ? 'AwaitingConfirmation' : 'Applied',
  };
}

export function buildApproveRefundCommand(
  preview: RefundApprovalPreview,
  input: { readonly amountPaise: number; readonly treatment: RefundTreatment; readonly effectiveAt: string | null },
  reason: string,
): ApproveRefundCommand {
  return {
    operationKey: crypto.randomUUID(),
    ...input,
    reason,
    expectedVersion: preview.receiptVersion,
    impactDigest: preview.impactDigest,
    confirmed: true,
    reviewedAccess: preview.access,
    reviewedPayment: {
      orderId: preview.orderId,
      confirmationId: preview.confirmationId,
      verifiedAmountPaise: preview.verifiedAmountPaise,
      requestedAmountPaise: preview.requestedAmountPaise,
      remainingAmountPaise: preview.remainingAmountPaise,
    },
  };
}

export const TREATMENT_CHOICES: readonly { readonly value: RefundTreatment; readonly label: string; readonly detail: string }[] = [
  { value: 'Preserve', label: 'Preserve access',
    detail: 'Record the refund only. No shop, term, member or restriction changes.' },
  { value: 'EndAt', label: 'End remaining access at a stated instant',
    detail: 'End this paid term, including grace, at the selected instant.' },
  { value: 'TermAdjustment', label: 'Adjust the paid-through date',
    detail: 'Replace the term’s paid-through boundary with the stated instant; ordinary rules follow from it.' },
];

/** Typed refusals that prove the frozen command was not recorded. */
export const RELEASING_REFUSALS: ReadonlySet<string> = new Set([
  'Refund.PreviewStale', 'Refund.AmountExceedsRemaining', 'Refund.AccessTreatmentUnavailable', 'Refund.ApprovalInvalid',
  'Refund.AlreadyDecided', 'Refund.RequestNotFound',
]);

const reasons: Readonly<Record<string, string>> = {
  'Refund.PreviewStale': 'the payment or its access changed after the preview',
  'Refund.AmountExceedsRemaining': 'the amount exceeds the request or what remains refundable on the verified payment',
  'Refund.AccessTreatmentUnavailable': 'this access treatment cannot apply to the payment’s current term at that instant',
  'Refund.ApprovalInvalid': 'the amount, reason or access treatment is incomplete',
  'Refund.AlreadyDecided': 'this refund request already has a decision',
  'Refund.RequestNotFound': 'this refund request is unavailable',
};

/** Whole paise from a rupee amount with at most two decimals; null for anything else or zero. */
export function parseRupees(value: string): number | null {
  const match = /^(\d+)(?:\.(\d{1,2}))?$/.exec(value.trim());
  if (!match) return null;
  const paise = Number(match[1]) * 100 + Number((match[2] ?? '').padEnd(2, '0'));
  return Number.isSafeInteger(paise) && paise > 0 && paise <= 1_000_000_000_000 ? paise : null;
}

/** An India Standard Time wall-clock entry (<c>YYYY-MM-DDTHH:mm[:ss]</c>) as an exact UTC instant. */
export function effectiveInstant(value: string): string | null {
  const match = /^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2})(:\d{2})?$/.exec(value.trim());
  if (!match) return null;
  const parsed = Date.parse(`${match[1]}${match[2] ?? ':00'}+05:30`);
  return Number.isFinite(parsed) ? new Date(parsed).toISOString() : null;
}

const reasonKeys: Readonly<Record<string, string>> = {
  'Refund.PreviewStale': 'resolution.refunds.reasons.PreviewStale',
  'Refund.AmountExceedsRemaining': 'resolution.refunds.reasons.AmountExceedsRemaining',
  'Refund.AccessTreatmentUnavailable': 'resolution.refunds.reasons.AccessTreatmentUnavailable',
  'Refund.ApprovalInvalid': 'resolution.refunds.reasons.ApprovalInvalid',
  'Refund.AlreadyDecided': 'resolution.refunds.reasons.AlreadyDecided',
  'Refund.RequestNotFound': 'resolution.refunds.reasons.RequestNotFound',
};

export interface RefundRefusalKey {
  readonly key: string;
  readonly reasonKey?: string;
}

export function refusalDescriptor(code: string | null, stillPending: boolean, wasPending: boolean): RefundRefusalKey {
  if (code === 'ManualPayment.RecentMfaRequired') return { key: 'resolution.refunds.errors.recentMfa' };
  if (code === 'ManualPayment.AccessDenied') return { key: 'resolution.refunds.errors.accessDenied' };
  if (stillPending) {
    return {
      key: code === 'Refund.OperationNotFound'
        ? 'resolution.refunds.errors.operationNotFound'
        : 'resolution.refunds.errors.unknownOutcome',
    };
  }
  const reasonKey = code ? reasonKeys[code] : undefined;
  if (wasPending && reasonKey) return { key: 'resolution.refunds.errors.notRecorded', reasonKey };
  return reasonKey ? { key: 'resolution.refunds.errors.notAvailable', reasonKey } : { key: 'resolution.refunds.errors.unavailable' };
}

export function refusalMessage(code: string | null, stillPending: boolean, wasPending: boolean): string {
  if (code === 'ManualPayment.RecentMfaRequired') return 'Sign in with MFA again to continue. The reviewed approval is kept.';
  if (code === 'ManualPayment.AccessDenied') return 'Billing access is required to approve refunds.';
  if (stillPending) return code === 'Refund.OperationNotFound'
    ? 'No approval is recorded under this key yet. The original key is kept: retry the exact approval or check again.'
    : 'The approval outcome is unknown. Check or retry the original approval; a new key is never created.';
  const reason = code ? reasons[code] : undefined;
  if (wasPending && reason) return `The approval was not recorded: ${reason}. Review the current preview and approve again.`;
  return reason ? `Not available: ${reason}.` : 'Refund approval is unavailable. Reload this request to try again.';
}

export function refundOutcomeKey(item: RefundIntakeItem): string {
  const code = item.providerState === 'Reserved' && item.observationReason
    ? item.observationReason
    : (item.providerState ?? item.status);
  return `resolution.refunds.outcomes.${code}`;
}

export function refundApprovedAmountKey(item: RefundIntakeItem): string {
  return item.providerState === 'Confirmed' || item.status === 'Confirmed'
    ? 'resolution.refunds.confirmedAmount'
    : 'resolution.refunds.approvedAmount';
}

export function assertMatchingRefundPreview(
  preview: RefundApprovalPreview,
  item: RefundIntakeItem | null,
): void {
  if (!item || preview.orderId !== item.orderId || preview.confirmationId !== item.confirmationId ||
    preview.verifiedAmountPaise !== item.paymentAmountPaise || preview.requestedAmountPaise !== item.amountPaise) {
    throw new Error('Unexpected payment in refund preview');
  }
}

function matchesReviewedPayment(
  result: RefundApprovalReceipt,
  payment: ApproveRefundCommand['reviewedPayment'],
  item: RefundIntakeItem | null,
): boolean {
  return result.orderId === (payment?.orderId ?? item?.orderId)
    && result.confirmationId === (payment?.confirmationId ?? item?.confirmationId);
}

function matchesReviewedAmounts(
  result: RefundApprovalReceipt,
  payment: ApproveRefundCommand['reviewedPayment'],
  item: RefundIntakeItem | null,
): boolean {
  return result.verifiedAmountPaise === (payment?.verifiedAmountPaise ?? item?.paymentAmountPaise)
    && result.requestedAmountPaise === (payment?.requestedAmountPaise ?? item?.amountPaise)
    && (!payment || result.remainingBeforePaise === payment.remainingAmountPaise);
}

export function assertMatchingRefundReceipt(
  result: RefundApprovalReceipt,
  command: ApproveRefundCommand,
  item: RefundIntakeItem | null,
  adminId: string,
): void {
  const payment = command.reviewedPayment;
  if (!matchesReviewedPayment(result, payment, item) ||
    !matchesReviewedAmounts(result, payment, item) ||
    (command.reviewedAccess && !sameAccess(result.access, command.reviewedAccess)) ||
    !sameInstant(result.access.effectiveAt, command.effectiveAt) ||
    result.reason !== command.reason || result.receiptVersion !== command.expectedVersion + 1) {
    throw new Error('Unexpected reviewed refund receipt');
  }
  if (result.operationKey !== command.operationKey || result.adminId !== adminId
    || result.approvedAmountPaise !== command.amountPaise || result.access.treatment !== command.treatment) {
    throw new Error('Unexpected refund approval identity');
  }
}
