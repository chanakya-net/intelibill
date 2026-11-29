import type { TranslocoService } from '@jsverse/transloco';
import type { CoverageExceptionPreview } from './coverage-exception-api.service';

/**
 * Producer-consumer wire code contract for Coverage Replacement Exceptions and Coverage Transfers.
 * Every list mirrors the owning PostgreSQL constraints/functions and licensing/merchant C# producers
 * so all nine admin locale dictionaries are verified for completeness without English fallbacks.
 */

// coverage_replacement_exceptions_state_check + coverage_replacement_exception_approvals_state_check + coverage_exception_stale
export const COVERAGE_EXCEPTION_STATES = [
  'AwaitingConsents', 'ReadyForReview', 'Blocked', 'Preparing', 'Consuming',
  'Applied', 'Refused', 'Aborting', 'Aborted',
] as const;

// public.coverage_exception_leg_activation
export const COVERAGE_EXCEPTION_ACTIVATIONS = [
  'Pending', 'Applying', 'Waiting', 'Acknowledged', 'TermEnded',
  'Closed', 'Suspended', 'NotApplicable', 'NeedsReview',
] as const;

// CoverageReplacementExceptionStore.Admin.cs (ListAdminAsync, ConsentLabel)
export const COVERAGE_EXCEPTION_CONSENT_STATUSES = ['AwaitingConsent', 'Accepted', 'Revoked'] as const;

// coverage_replacement_exceptions_overlap_disposition_check / CoverageReplacementExceptionsV1
export const COVERAGE_EXCEPTION_DISPOSITIONS = ['Wait', 'CourtesyBridge'] as const;

// CollectBlockingReasons + CoverageReplacementExceptionStore + CoverageExceptionAcknowledgements + MerchantCoverageExceptionReceiver
export const COVERAGE_EXCEPTION_REASONS = [
  'BillingOwnerChanged', 'OutgoingConsentRevoked', 'OutgoingConsentMissing',
  'IncomingConsentRevoked', 'IncomingConsentMissing', 'MemberCapacityExceeded',
  'PaidCutoverElapsed', 'ProposalExpired', 'TermUnavailable', 'ShopSuspended',
  'PermitEvidenceChanged', 'ProposalStale', 'ApprovalAlreadyRecorded',
  'SourceChanged', 'ConsentRevoked', 'MerchantRefused', 'ConsumeRefused',
  'StateChanged', 'PrepareExpired', 'UnseenPermitEvidence', 'OutgoingChanged',
  'GrantVersionChanged', 'GrantOverlap', 'Aborted', 'AlreadyConsumed',
  'CommandExpired', 'AffiliationChanged', 'OutgoingConsentInvalid',
  'IncomingConsentInvalid', 'PermitExceedsCutover', 'ExceptionBusy',
  'AlreadyAborted', 'PrepareMissingOrChanged', 'FenceChanged',
] as const;

// coverage_transfer_progress_state_check + transfer_activation_state + CoverageTransferStore.Decision.cs
export const COVERAGE_TRANSFER_STATES = [
  'Preparing', 'Scheduled', 'Consuming', 'PendingActivation',
  'Applied', 'NeedsReview', 'Refused', 'Aborted',
] as const;

// coverage_transfer_consents_purpose_check
export const COVERAGE_TRANSFER_CONSENT_PURPOSES = [
  'SourceBillingOwner', 'DestinationBillingOwner', 'ShopOwner',
] as const;

// CoverageTransferStore.Views.cs (Status)
export const COVERAGE_TRANSFER_CONSENT_STATUSES = ['AwaitingConsent', 'Accepted', 'Revoked', 'Stale'] as const;

// original_transfer_blocker + coverage_transfer_blocker + CoverageTransferStore.{Approval,Apply} + MerchantCoverageTransferReceiver
export const COVERAGE_TRANSFER_REASONS = [
  'NotFound', 'AllocationCommitted', 'Expired', 'EvidenceChanged', 'SourceChanged',
  'PermitEvidenceChanged', 'FundingChanged', 'AllocationRequiresNewConsent',
  'CompetingCoverageChange', 'OutstandingPermit', 'AwaitingConsent', 'Revoked', 'Stale',
  'ProposalChanged', 'ConsentChanged', 'AllocationElapsed', 'DestinationRestricted',
  'PrepareChanged', 'AlreadyActivated', 'AlreadyAborted', 'CutoverElapsed',
  'ShopConsentMissing', 'ShopConsentSuperseded', 'ShopOwnerChanged', 'AffiliationChanged',
  'AccountRestricted', 'MemberCapacityExceeded', 'PermitCrossesCutover', 'TransferBusy',
] as const;

export const COVERAGE_RESOLUTION_REQUIRED_KEYS: readonly string[] = [
  ...COVERAGE_EXCEPTION_STATES.map((code) => `resolution.coverageExceptions.states.${code}`),
  ...COVERAGE_EXCEPTION_ACTIVATIONS.map((code) => `resolution.coverageExceptions.activation.${code}`),
  ...COVERAGE_EXCEPTION_CONSENT_STATUSES.map((code) => `resolution.coverageExceptions.consents.${code}`),
  ...COVERAGE_EXCEPTION_DISPOSITIONS.map((code) => `resolution.coverageExceptions.dispositions.${code}`),
  ...COVERAGE_EXCEPTION_REASONS.map((code) => `resolution.coverageExceptions.reasons.${code}`),
  'resolution.coverageExceptions.unknownState',
  'resolution.coverageExceptions.unknownReason',
  'resolution.coverageExceptions.unknownActivation',
  'resolution.coverageExceptions.unknownConsent',
  'resolution.coverageExceptions.unknownDisposition',
  ...COVERAGE_TRANSFER_STATES.map((code) => `resolution.coverageTransfers.states.${code}`),
  ...COVERAGE_TRANSFER_CONSENT_PURPOSES.map((code) => `resolution.coverageTransfers.consentPurposes.${code}`),
  ...COVERAGE_TRANSFER_CONSENT_STATUSES.map((code) => `resolution.coverageTransfers.consentStatuses.${code}`),
  ...COVERAGE_TRANSFER_REASONS.map((code) => `resolution.coverageTransfers.reasons.${code}`),
  'resolution.coverageTransfers.unknownState',
  'resolution.coverageTransfers.unknownReason',
  'resolution.coverageTransfers.unknownConsentPurpose',
  'resolution.coverageTransfers.unknownConsentStatus',
];

const EXCEPTION_STATE_SET = new Set<string>(COVERAGE_EXCEPTION_STATES);
const EXCEPTION_ACTIVATION_SET = new Set<string>(COVERAGE_EXCEPTION_ACTIVATIONS);
const EXCEPTION_CONSENT_SET = new Set<string>(COVERAGE_EXCEPTION_CONSENT_STATUSES);
const EXCEPTION_DISPOSITION_SET = new Set<string>(COVERAGE_EXCEPTION_DISPOSITIONS);
const EXCEPTION_REASON_SET = new Set<string>(COVERAGE_EXCEPTION_REASONS);
const TRANSFER_STATE_SET = new Set<string>(COVERAGE_TRANSFER_STATES);
const TRANSFER_PURPOSE_SET = new Set<string>(COVERAGE_TRANSFER_CONSENT_PURPOSES);
const TRANSFER_CONSENT_STATUS_SET = new Set<string>(COVERAGE_TRANSFER_CONSENT_STATUSES);
const TRANSFER_REASON_SET = new Set<string>(COVERAGE_TRANSFER_REASONS);

function translateKnownOrFallback(
  transloco: TranslocoService,
  keyPrefix: string,
  known: ReadonlySet<string>,
  value: string | null | undefined,
  fallbackKey: string,
  appendCodeOnUnknown: boolean,
): string {
  if (!value) {
    return '';
  }
  if (known.has(value)) {
    const key = `${keyPrefix}.${value}`;
    const translated = transloco.translate(key);
    if (translated !== key) {
      return translated;
    }
  }
  const fallback = transloco.translate(fallbackKey);
  return appendCodeOnUnknown ? `${fallback} (${value})` : fallback;
}

export function translateExceptionState(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageExceptions.states',
    EXCEPTION_STATE_SET,
    value,
    'resolution.coverageExceptions.unknownState',
    true,
  );
}

export function translateExceptionActivation(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageExceptions.activation',
    EXCEPTION_ACTIVATION_SET,
    value,
    'resolution.coverageExceptions.unknownActivation',
    true,
  );
}

export function translateExceptionConsent(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageExceptions.consents',
    EXCEPTION_CONSENT_SET,
    value,
    'resolution.coverageExceptions.unknownConsent',
    true,
  );
}

export function translateExceptionDisposition(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageExceptions.dispositions',
    EXCEPTION_DISPOSITION_SET,
    value,
    'resolution.coverageExceptions.unknownDisposition',
    true,
  );
}

export function translateExceptionReason(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageExceptions.reasons',
    EXCEPTION_REASON_SET,
    value,
    'resolution.coverageExceptions.unknownReason',
    false,
  );
}

export function collectExceptionBlockingCodes(preview: CoverageExceptionPreview): readonly string[] {
  const seen = new Set<string>();
  const codes: string[] = [];
  for (const reason of preview.blockingReasons) {
    if (reason && !seen.has(reason)) {
      seen.add(reason);
      codes.push(reason);
    }
  }
  if (!preview.canApprove && preview.stateReason && !seen.has(preview.stateReason)) {
    codes.push(preview.stateReason);
  }
  return codes;
}

export function translateTransferState(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageTransfers.states',
    TRANSFER_STATE_SET,
    value,
    'resolution.coverageTransfers.unknownState',
    true,
  );
}

export function translateTransferConsentPurpose(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageTransfers.consentPurposes',
    TRANSFER_PURPOSE_SET,
    value,
    'resolution.coverageTransfers.unknownConsentPurpose',
    true,
  );
}

export function translateTransferConsentStatus(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageTransfers.consentStatuses',
    TRANSFER_CONSENT_STATUS_SET,
    value,
    'resolution.coverageTransfers.unknownConsentStatus',
    true,
  );
}

export function translateTransferReason(transloco: TranslocoService, value: string | null | undefined): string {
  return translateKnownOrFallback(
    transloco,
    'resolution.coverageTransfers.reasons',
    TRANSFER_REASON_SET,
    value,
    'resolution.coverageTransfers.unknownReason',
    false,
  );
}
