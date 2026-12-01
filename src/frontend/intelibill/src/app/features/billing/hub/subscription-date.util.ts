import { BILLING_TIME_ZONE } from '../status/subscription-status.models';

/** Formats an ISO instant as a friendly calendar date in IST (e.g. "15 Dec 2026") for everyday shop UI. */
export function formatFriendlyBillingDate(value: string | null | undefined, locale: string): string | null {
  if (!value) {
    return null;
  }
  const timestamp = Date.parse(value);
  if (!Number.isFinite(timestamp)) {
    return null;
  }
  try {
    return new Intl.DateTimeFormat(locale, {
      timeZone: BILLING_TIME_ZONE,
      day: 'numeric',
      month: 'short',
      year: 'numeric',
    }).format(new Date(timestamp));
  } catch {
    return new Intl.DateTimeFormat('en-IN', {
      timeZone: BILLING_TIME_ZONE,
      day: 'numeric',
      month: 'short',
      year: 'numeric',
    }).format(new Date(timestamp));
  }
}

/** Formats an ISO instant as a short day + month label in IST (e.g. "15 Dec") for timeline rows. */
export function formatShortBillingDate(value: string | null | undefined, locale: string): string | null {
  if (!value) {
    return null;
  }
  const timestamp = Date.parse(value);
  if (!Number.isFinite(timestamp)) {
    return null;
  }
  try {
    return new Intl.DateTimeFormat(locale, {
      timeZone: BILLING_TIME_ZONE,
      day: 'numeric',
      month: 'short',
    }).format(new Date(timestamp));
  } catch {
    return new Intl.DateTimeFormat('en-IN', {
      timeZone: BILLING_TIME_ZONE,
      day: 'numeric',
      month: 'short',
    }).format(new Date(timestamp));
  }
}

/** Computes whole days remaining between reference time and deadline (at least 0); null when invalid. */
export function computeRemainingDays(
  deadline: string | null | undefined,
  referenceNow: string | null | undefined,
): number | null {
  if (!deadline) {
    return null;
  }
  const endMs = Date.parse(deadline);
  const nowMs = referenceNow ? Date.parse(referenceNow) : Date.now();
  if (!Number.isFinite(endMs) || !Number.isFinite(nowMs)) {
    return null;
  }
  const diffMs = endMs - nowMs;
  if (diffMs <= 0) {
    return 0;
  }
  return Math.ceil(diffMs / 86_400_000);
}

/** Computes elapsed percentage (0..100) between startsAt and endsAt for a simple visual progress bar. */
export function computeTermProgressPercent(
  startsAt: string | null | undefined,
  endsAt: string | null | undefined,
  referenceNow: string | null | undefined,
): number | null {
  if (!startsAt || !endsAt) {
    return null;
  }
  const startMs = Date.parse(startsAt);
  const endMs = Date.parse(endsAt);
  const nowMs = referenceNow ? Date.parse(referenceNow) : Date.now();
  if (!Number.isFinite(startMs) || !Number.isFinite(endMs) || !Number.isFinite(nowMs) || endMs <= startMs) {
    return null;
  }
  const ratio = ((nowMs - startMs) / (endMs - startMs)) * 100;
  return Math.max(4, Math.min(100, Math.round(ratio)));
}
