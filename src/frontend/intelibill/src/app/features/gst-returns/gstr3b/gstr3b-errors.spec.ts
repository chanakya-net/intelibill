import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';

import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { GSTR3B_ERROR_KEYS } from './gstr3b-errors';

describe('GSTR3B_ERROR_KEYS', () => {
  function resolve(code: string): string {
    return TestBed.inject(ApiErrorMessageService).resolve(
      { error: { code } },
      { fallbackKey: 'gstReturns.gstr3b.errors.write', codeMap: GSTR3B_ERROR_KEYS },
    ).messageKey;
  }

  it.each([
    ['Gstr3b.PeriodInvalid', 'gstReturns.gstr3b.errors.periodInvalid'],
    ['Gstr3b.PeriodNotForFrequency', 'gstReturns.gstr3b.errors.periodNotForFrequency'],
    ['Gstr3b.AdjustmentNotFound', 'gstReturns.gstr3b.errors.adjustmentNotFound'],
    ['Gstr3b.RcmOffsetSourceUnavailable', 'gstReturns.gstr3b.errors.rcmOffsetSourceUnavailable'],
    ['Gstr3b.RcmOffsetExceedsEligible', 'gstReturns.gstr3b.errors.rcmOffsetExceedsEligible'],
    ['Gstr3b.ExportViewInvalid', 'gstReturns.gstr3b.errors.exportViewInvalid'],
    ['Gstr3b.AdjustmentAlreadyReversed', 'gstReturns.gstr3b.errors.alreadyReversed'],
  ])('explains the worksheet refusal %s with %s', (code, expectedKey) => {
    expect(resolve(code)).toBe(expectedKey);
  });

  it('falls back to the operation message for an unknown worksheet code', () => {
    expect(resolve('Gstr3b.SomethingNew')).toBe('gstReturns.gstr3b.errors.write');
  });
});
