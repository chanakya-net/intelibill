/** A .NET invariant `TimeSpan` (`[d.]hh:mm:ss[.fffffff]`), nonnegative, as the finance contract supplies it. */
const timeSpan = /^(?:(\d+)\.)?([01]\d|2[0-3]):([0-5]\d):([0-5]\d)(?:\.(\d{1,7}))?$/;

export type InvoiceTargetDuration =
  | { readonly kind: 'elapsed'; readonly text: string }
  | { readonly kind: 'immediate' }
  | { readonly kind: 'invalid' };

/**
 * Presents the configured invoice issuance target as localized elapsed units (never a calendar date). Zero means
 * immediately; anything that is not a nonnegative invariant `TimeSpan` is invalid, so no target is implied.
 */
export function describeInvoiceTarget(value: string | null, locale: string): InvoiceTargetDuration {
  const match = value === null ? null : timeSpan.exec(value);
  if (!match) return { kind: 'invalid' };
  const [, days, hours, minutes, seconds, fraction] = match;
  const exactSeconds = trimDecimal(`${Number(seconds)}.${fraction ?? ''}`);
  const units: [Intl.NumberFormatOptions['unit'], string][] = [
    ['day', String(Number(days ?? '0'))], ['hour', String(Number(hours))], ['minute', String(Number(minutes))],
    ['second', exactSeconds],
  ];
  const parts = units.filter(([, amount]) => Number(amount) !== 0)
    .map(([unit, amount]) => formatUnit(locale, unit, amount));
  if (parts.length === 0) return { kind: 'immediate' };
  return { kind: 'elapsed', text: new Intl.ListFormat(locale, { type: 'unit', style: 'long' }).format(parts) };
}

function formatUnit(locale: string, unit: Intl.NumberFormatOptions['unit'], amount: string): string {
  const format = new Intl.NumberFormat(locale, { style: 'unit', unit, unitDisplay: 'long', maximumFractionDigits: 7 });
  // A decimal string keeps every recorded digit; Intl formats it exactly.
  return format.format(amount as unknown as number);
}

function trimDecimal(value: string): string {
  return value.includes('.') ? value.replace(/\.?0+$/, '') || '0' : value;
}
