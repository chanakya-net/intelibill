import { describe, expect, it } from 'vitest';

import { fiscalYearOfGstr3bPeriod, gstr3bActions, gstr3bFeature, toGstr3bPeriod } from './gstr3b.state';

const april = { period: '2026-04', periodKind: 'Quarter' as const };
const january = { period: '2027-01', periodKind: 'Quarter' as const };

describe('GSTR-3B worksheet state', () => {
  it('uses calendar quarter API keys and preserves the monthly period key', () => {
    expect(toGstr3bPeriod(april)).toBe('2026-Q2');
    expect(toGstr3bPeriod(january)).toBe('2027-Q1');
    expect(toGstr3bPeriod({ period: '2026-04', periodKind: 'Month' })).toBe('2026-04');
  });

  it('finds the fiscal year for bookmarked calendar quarters', () => {
    expect(fiscalYearOfGstr3bPeriod('2025-Q1')).toBe(2024);
    expect(fiscalYearOfGstr3bPeriod('2025-Q2')).toBe(2025);
    expect(fiscalYearOfGstr3bPeriod('2025-03')).toBe(2024);
    expect(fiscalYearOfGstr3bPeriod('2025-Q5')).toBeNull();
  });

  it('ignores a stale failure while a different period loads', () => {
    const first = gstr3bFeature.reducer(undefined, gstr3bActions.load({ period: '2026-04', requestId: 'old' }));
    const next = gstr3bFeature.reducer(first, gstr3bActions.load({ period: '2026-05', requestId: 'new' }));
    const stale = gstr3bFeature.reducer(next, gstr3bActions.loadFailed({ requestId: 'old', error: 'stale' }));
    expect(stale).toBe(next);
    expect(stale.period).toBe('2026-05');
    expect(stale.loading).toBe(true);
  });
});
