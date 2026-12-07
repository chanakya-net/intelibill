export const DEFAULT_FISCAL_YEAR_START_MONTH = 4;

export interface FiscalMonthLabelsOptions {
  readonly fiscalYearStartMonth?: number;
  readonly monthFormat?: 'short' | 'long' | 'narrow';
}

export interface FiscalQuarterLabelParams {
  readonly n: number;
  readonly fy: string;
}

export type FiscalQuarterLabelFormatter =
  | string
  | ((params: FiscalQuarterLabelParams) => string);

const MONTHS_PER_YEAR = 12;
const QUARTERS_PER_YEAR = 4;
const YEAR_MONTH_PATTERN = /^(\d{4})-(\d{2})$/;
const EN_DASH = '–';

function normalizeFiscalStartMonth(startMonth: number): number {
  return Number.isInteger(startMonth) && startMonth >= 1 && startMonth <= MONTHS_PER_YEAR
    ? startMonth
    : DEFAULT_FISCAL_YEAR_START_MONTH;
}

export function formatFiscalYearLabel(
  fiscalYear: number,
  fiscalYearStartMonth = DEFAULT_FISCAL_YEAR_START_MONTH,
): string {
  const startMonth = normalizeFiscalStartMonth(fiscalYearStartMonth);
  if (startMonth === 1) {
    return String(fiscalYear);
  }
  const nextYearShort = String((fiscalYear + 1) % 100).padStart(2, '0');
  return `${fiscalYear}${EN_DASH}${nextYearShort}`;
}

export function formatFiscalMonthLabels(
  locale: string,
  options?: FiscalMonthLabelsOptions,
): readonly string[] {
  const startMonth = normalizeFiscalStartMonth(
    options?.fiscalYearStartMonth ?? DEFAULT_FISCAL_YEAR_START_MONTH,
  );
  const monthFormat = options?.monthFormat ?? 'short';
  const formatter = new Intl.DateTimeFormat(locale, {
    month: monthFormat,
    timeZone: 'UTC',
  });
  const labels: string[] = [];

  for (let offset = 0; offset < MONTHS_PER_YEAR; offset++) {
    const monthIndex = (startMonth - 1 + offset) % MONTHS_PER_YEAR;
    // Fixed non-leap year at UTC midnight on day 1 avoids local timezone rollovers across months.
    labels.push(formatter.format(new Date(Date.UTC(2026, monthIndex, 1))));
  }

  return labels;
}

export function formatFiscalQuarterLabels(
  fiscalYear: number,
  formatter?: FiscalQuarterLabelFormatter,
  fiscalYearStartMonth = DEFAULT_FISCAL_YEAR_START_MONTH,
): readonly string[] {
  const fy = formatFiscalYearLabel(fiscalYear, fiscalYearStartMonth);
  const labels: string[] = [];

  for (let quarter = 1; quarter <= QUARTERS_PER_YEAR; quarter++) {
    labels.push(applyQuarterFormatter(quarter, fy, formatter));
  }

  return labels;
}

export function formatPeriodMonthLabel(
  period: string,
  locale: string,
  monthFormat: 'short' | 'long' = 'short',
): string {
  const parsed = parsePeriodMonth(period);
  if (!parsed) {
    return period;
  }
  const formatter = new Intl.DateTimeFormat(locale, {
    month: monthFormat,
    year: 'numeric',
    timeZone: 'UTC',
  });
  return formatter.format(new Date(Date.UTC(parsed.year, parsed.month - 1, 1)));
}

export function fiscalYearOfPeriod(
  period: string,
  fiscalYearStartMonth = DEFAULT_FISCAL_YEAR_START_MONTH,
): number | null {
  const parsed = parsePeriodMonth(period);
  if (!parsed) {
    return null;
  }
  const startMonth = normalizeFiscalStartMonth(fiscalYearStartMonth);
  return parsed.month >= startMonth ? parsed.year : parsed.year - 1;
}

function applyQuarterFormatter(
  quarter: number,
  fy: string,
  formatter?: FiscalQuarterLabelFormatter,
): string {
  if (typeof formatter === 'function') {
    return formatter({ n: quarter, fy });
  }
  if (typeof formatter === 'string') {
    return formatter
      .replaceAll('{{n}}', String(quarter))
      .replaceAll('{{fy}}', fy);
  }
  return `Q${quarter} ${fy}`;
}

function parsePeriodMonth(period: string): { readonly year: number; readonly month: number } | null {
  const match = YEAR_MONTH_PATTERN.exec(period.trim());
  if (!match) {
    return null;
  }
  const year = Number(match[1]);
  const month = Number(match[2]);
  if (month < 1 || month > MONTHS_PER_YEAR) {
    return null;
  }
  return { year, month };
}
