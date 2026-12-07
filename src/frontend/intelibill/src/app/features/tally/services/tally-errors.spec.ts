import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';

import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { TALLY_ERROR_KEYS } from './tally-errors';

describe('TALLY_ERROR_KEYS', () => {
  it.each([
    ['Export.InvalidDateRange', 'tally.export.dateOrder'],
    ['Export.DateRangeTooLong', 'tally.export.dateLimit'],
  ])('explains the date range refusal %s with %s', (code, expectedKey) => {
    const resolved = TestBed.inject(ApiErrorMessageService).resolve(
      { error: { code } },
      { fallbackKey: 'tally.errors.requestFailed', codeMap: TALLY_ERROR_KEYS },
    );

    expect(resolved.messageKey).toBe(expectedKey);
  });
});
