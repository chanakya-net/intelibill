import { describe, expect, it } from 'vitest';

import {
  effectiveFromToMonth,
  isFinancialYearStartMonth,
  isQuarterStartMonth,
  monthToEffectiveFrom,
} from './shop-gst-filing-profile-form.helper';

describe('shop-gst-filing-profile-form.helper', () => {
  it('converts YYYY-MM month values to first-of-month ISO dates and rejects invalid input', () => {
    expect(monthToEffectiveFrom('2026-04')).toBe('2026-04-01');
    expect(monthToEffectiveFrom(' 2026-12 ')).toBe('2026-12-01');
    expect(monthToEffectiveFrom('2026-13')).toBeNull();
    expect(monthToEffectiveFrom('')).toBeNull();
  });

  it('extracts YYYY-MM from ISO effectiveFrom dates', () => {
    expect(effectiveFromToMonth('2026-07-01')).toBe('2026-07');
    expect(effectiveFromToMonth('invalid')).toBe('');
  });

  it('recognizes quarter starts and financial year start', () => {
    expect(isQuarterStartMonth('2026-01')).toBe(true);
    expect(isQuarterStartMonth('2026-04')).toBe(true);
    expect(isQuarterStartMonth('2026-07')).toBe(true);
    expect(isQuarterStartMonth('2026-10')).toBe(true);
    expect(isQuarterStartMonth('2026-05')).toBe(false);

    expect(isFinancialYearStartMonth('2026-04')).toBe(true);
    expect(isFinancialYearStartMonth('2026-07')).toBe(false);
  });
});
