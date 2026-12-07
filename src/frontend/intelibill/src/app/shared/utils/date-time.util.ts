export function formatLocalIsoDate(date: Date): string {
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

export function parseDateOnlyAsLocalDate(value: string): Date {
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day) {
    return new Date(value);
  }

  return new Date(year, month - 1, day);
}

/** The calendar day after a YYYY-MM-DD date, counted on local calendar fields so no time zone can shift it. */
export function nextIsoDate(value: string): string {
  const date = parseDateOnlyAsLocalDate(value);
  date.setDate(date.getDate() + 1);
  return formatLocalIsoDate(date);
}

export function formatUtcIsoInstant(date: Date): string {
  return date.toISOString();
}
