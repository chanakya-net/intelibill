import { describe, expect, it } from 'vitest';

import bn from '../../../../public/assets/i18n/bn-IN.json';
import en from '../../../../public/assets/i18n/en-IN.json';
import gu from '../../../../public/assets/i18n/gu-IN.json';
import hi from '../../../../public/assets/i18n/hi-IN.json';
import kn from '../../../../public/assets/i18n/kn-IN.json';
import ml from '../../../../public/assets/i18n/ml-IN.json';
import mr from '../../../../public/assets/i18n/mr-IN.json';
import ta from '../../../../public/assets/i18n/ta-IN.json';
import te from '../../../../public/assets/i18n/te-IN.json';

function leaves(value: unknown, prefix = ''): string[] {
  if (typeof value === 'string') {
    return [prefix];
  }
  return Object.entries(value as Record<string, unknown>).flatMap(([key, nested]) =>
    leaves(nested, prefix ? `${prefix}.${key}` : key),
  );
}

function resolve(root: Record<string, unknown>, path: string): unknown {
  return path.split('.').reduce<unknown>((current, key) => {
    if (!current || typeof current !== 'object') {
      return undefined;
    }
    return (current as Record<string, unknown>)[key];
  }, root);
}

const REQUIRED_GST_CREDIT_NOTE_KEYS = [
  'sales.gstCreditNote.title',
  'sales.gstCreditNote.number',
  'sales.gstCreditNote.date',
  'sales.gstCreditNote.originalInvoice',
  'sales.gstCreditNote.originalInvoiceDate',
  'sales.gstCreditNote.reason.salesReturn',
  'sales.gstCreditNote.status.issued',
  'sales.gstCreditNote.status.cancelled',
  'sales.gstCreditNote.print',
  'sales.gstCreditNote.printFor',
  'sales.gstCreditNote.summaryBadge',
  'sales.gstCreditNote.cancelledMark',
  'sales.gstCreditNote.noteValue',
  'sales.gstCreditNote.notIssuedNoDocument',
  'sales.gstCreditNote.notIssuedNoTax',
  'sales.gstCreditNote.loadFailed',
  'shops.taxProfile.creditNoteSeriesCode',
  'shops.taxProfile.creditNoteSeriesCodeHint',
  'shops.taxProfile.validation.creditNoteSeriesCodeInvalid',
  'shops.taxProfile.validation.seriesCodesMustDiffer',
  'apiErrors.gstLedgerPeriodInvalid',
  'apiErrors.gstLedgerBackfillConflict',
  'apiErrors.gstCreditNoteTimeLimitExpired',
  'apiErrors.gstCreditNoteOriginalPeriodClosed',
  'apiErrors.gstCreditNoteNotFound',
  'apiErrors.saleCreditNoteAlreadyIssued',
  'apiErrors.saleCreditNoteDoesNotMatchReturn',
  'apiErrors.invoiceSeriesNatureConflict',
  'apiErrors.taxProfileCreditNoteSeriesInvalid',
  'apiErrors.taxProfileSeriesCodesMustDiffer',
] as const;

describe('Sales GST credit note and store credit voucher i18n coverage', () => {
  const allLocales: readonly [string, Record<string, unknown>][] = [
    ['en-IN', en],
    ['hi-IN', hi],
    ['bn-IN', bn],
    ['gu-IN', gu],
    ['kn-IN', kn],
    ['ml-IN', ml],
    ['mr-IN', mr],
    ['ta-IN', ta],
    ['te-IN', te],
  ];

  it.each(allLocales)('%s defines every GST credit note, series and API error key', (code, locale) => {
    expect(leaves(locale['sales']).sort()).toEqual(leaves(en.sales).sort());
    for (const key of REQUIRED_GST_CREDIT_NOTE_KEYS) {
      const value = resolve(locale, key);
      expect(typeof value, `${code} missing ${key}`).toBe('string');
      expect((value as string).trim().length, `${code} empty ${key}`).toBeGreaterThan(0);
    }
  });

  it('uses store credit voucher wording in en-IN for store credit keys', () => {
    expect(en.sales.creditNotes.title).toBe('Store Credit Vouchers');
    expect(en.sales.creditNotes.print.title).toBe('Store Credit Voucher');
    expect(en.sales.returns.preview.payoutDestinations.creditNote).toBe('Store Credit Voucher');
    expect(en.sales.newSale.creditNote.sectionLabel).toBe('Store Credit Voucher');
  });
});
