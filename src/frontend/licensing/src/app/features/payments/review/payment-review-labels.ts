export const paymentReviewId = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

export const rejectedReviewCodes: ReadonlySet<string> = new Set([
  'PaymentReview.InvalidDecision',
  'PaymentReview.CaseVersionConflict',
  'PaymentReview.RecoveryUnavailable',
]);

export const paymentReviewFallbackLabels: Readonly<Record<string, string>> = {
  ReceivingPinMismatch: 'Receiving account, environment or order mismatch',
  CurrencyMismatch: 'Currency mismatch',
  Underpayment: 'Underpayment',
  Overpayment: 'Overpayment',
  DuplicateFunds: 'Duplicate funds',
  ReservationExpired: 'Capacity reservation expired',
  ReservationChanged: 'Reserved capacity changed before application',
  SourceChanged: 'Subscription capacity changed',
  ReservationBusy: 'Another capacity reservation was active',
  CoverageChanged: 'Coverage revision changed',
  TermUnavailable: 'Accepted period unavailable',
  CaptureTimeUnproven: 'Capture timing unavailable',
  RestorationPending: 'Access restoration pending',
  AcceptedTermsUnavailable: 'Accepted terms unavailable',
  RefundReviewPending: 'Referred for refund review',
  NoAccessDecisionRecorded: 'No-access decision recorded',
  AcceptedTermsRecovered: 'Original accepted terms recovered',
};

export function paymentReviewErrorKey(recentMfa: boolean, hasPending: boolean, code: string | null): string {
  if (recentMfa) return 'resolution.paymentReview.errors.recentMfa';
  if (hasPending) return 'resolution.paymentReview.errors.unresolved';
  if (code && rejectedReviewCodes.has(code)) return 'resolution.paymentReview.errors.declined';
  return 'resolution.paymentReview.errors.unavailable';
}
