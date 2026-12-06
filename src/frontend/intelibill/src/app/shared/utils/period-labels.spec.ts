import { describe, expect, it } from 'vitest';

import {
  fiscalYearOfPeriod,
  formatFiscalMonthLabels,
  formatFiscalQuarterLabels,
  formatFiscalYearLabel,
  formatPeriodMonthLabel,
} from './period-labels';

describe('period-labels utilities', () => {
  it('formats fiscal year labels with an en-dash for non-January starts and plain year for January', () => {
    expect(formatFiscalYearLabel(2026)).toBe('2026–27');
    expect(formatFiscalYearLabel(2099)).toBe('2099–00');
    expect(formatFiscalYearLabel(2026, 1)).toBe('2026');
  });

  it('formats 12 month labels in fiscal order using Intl.DateTimeFormat for the active locale', () => {
    const labels = formatFiscalMonthLabels('en-IN');

    expect(labels).toHaveLength(12);
    expect(labels[0]).toBe('Apr');
    expect(labels[8]).toBe('Dec');
    expect(labels[9]).toBe('Jan');
    expect(labels[11]).toBe('Mar');

    const calendarLabels = formatFiscalMonthLabels('en-IN', { fiscalYearStartMonth: 1 });
    expect(calendarLabels[0]).toBe('Jan');
    expect(calendarLabels[11]).toBe('Dec');

    const hindiLabels = formatFiscalMonthLabels('hi-IN');
    expect(hindiLabels).toHaveLength(12);
    expect(hindiLabels[0]).not.toBe('Apr');
  });

  it('formats fiscal quarter labels with default, template string, or callback formatters', () => {
    expect(formatFiscalQuarterLabels(2026)).toEqual([
      'Q1 2026–27',
      'Q2 2026–27',
      'Q3 2026–27',
      'Q4 2026–27',
    ]);

    expect(formatFiscalQuarterLabels(2026, 'Quarter {{n}} ({{fy}})')).toEqual([
      'Quarter 1 (2026–27)',
      'Quarter 2 (2026–27)',
      'Quarter 3 (2026–27)',
      'Quarter 4 (2026–27)',
    ]);

    expect(formatFiscalQuarterLabels(2026, ({ n, fy }) => `T${n}/${fy}`)).toEqual([
      'T1/2026–27',
      'T2/2026–27',
      'T3/2026–27',
      'T4/2026–27',
    ]);
  });

  it('formats individual yyyy-MM period labels and resolves fiscal years across the April boundary', () => {
    expect(formatPeriodMonthLabel('2026-04', 'en-IN')).toContain('2026');
    expect(formatPeriodMonthLabel('2026-04', 'en-IN')).toContain('Apr');
    expect(formatPeriodMonthLabel('not-a-period', 'en-IN')).toBe('not-a-period');

    expect(fiscalYearOfPeriod('2026-04')).toBe(2026);
    expect(fiscalYearOfPeriod('2027-03')).toBe(2026);
    expect(fiscalYearOfPeriod('2026-03')).toBe(2025);
    expect(fiscalYearOfPeriod('2026-13')).toBeNull();
  });
});
