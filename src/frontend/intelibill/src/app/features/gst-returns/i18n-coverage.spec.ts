import { describe, expect, it } from 'vitest';
import { GSTR2B_ERROR_CODES } from './gstr2b/gstr2b.errors';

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

const REQUIRED_GST_RETURN_KEYS = [
  'nav.gstReturns',
  'gstReturns.title',
  'gstReturns.quarter',
  'gstReturns.overview.fiscalYear',
  'gstReturns.overview.returnType.gstr1',
  'gstReturns.overview.returnType.iff',
  'gstReturns.overview.returnType.gstr3b',
  'gstReturns.overview.status.open',
  'gstReturns.overview.status.prepared',
  'gstReturns.overview.status.filed',
  'gstReturns.overview.arn',
  'gstReturns.overview.filedOn',
  'gstReturns.overview.carriedForward',
  'gstReturns.overview.empty',
  'gstReturns.overview.notApplicableTitle',
  'gstReturns.file.title',
  'gstReturns.file.arnLabel',
  'gstReturns.file.arnHint',
  'gstReturns.file.filedOnLabel',
  'gstReturns.file.hashLabel',
  'gstReturns.file.confirm',
  'gstReturns.file.cancel',
  'gstReturns.file.ownerOnly',
  'gstReturns.gstr1.title',
  'gstReturns.gstr1.type.gstr1',
  'gstReturns.gstr1.type.iff',
  'gstReturns.gstr1.sections.b2b',
  'gstReturns.gstr1.sections.b2cl',
  'gstReturns.gstr1.sections.b2cs',
  'gstReturns.gstr1.sections.cdnr',
  'gstReturns.gstr1.sections.cdnur',
  'gstReturns.gstr1.sections.exemp',
  'gstReturns.gstr1.sections.hsnB2b',
  'gstReturns.gstr1.sections.hsnB2c',
  'gstReturns.gstr1.sections.docs',
  'gstReturns.gstr1.checklist.SnapshotlessSales.title',
  'gstReturns.gstr1.checklist.MissingHsn.title',
  'gstReturns.gstr1.checklist.InvalidBuyerGstin.title',
  'gstReturns.gstr1.checklist.PeriodNotEnded.title',
  'gstReturns.gstr1.checklist.GstinChangedInPeriod.title',
  'gstReturns.gstr1.checklist.NeedsClassReview.title',
  'gstReturns.gstr1.checklist.CreditNoteTimeLimit.title',
  'gstReturns.gstr1.checklist.NumberingGaps.title',
  'gstReturns.gstr1.checklist.PreviousPeriodNotFiled.title',
  'gstReturns.gstr1.checklist.CarriedForward.title',
  'gstReturns.gstr1.checklist.RefusedSupplyTypes.title',
  'gstReturns.gstr1.checklist.UnprojectedSales.title',
  'gstReturns.gstr1.actions.downloadJson',
  'gstReturns.gstr1.actions.downloadExcel',
  'gstReturns.gstr1.actions.markPrepared',
  'gstReturns.gstr1.actions.markFiled',
  'gstReturns.gstr1.actions.rebuildLedger',
  'gstReturns.gstr1.draftNotice',
  'gstReturns.gstr1.carriedForwardNote',
  'gstReturns.gstr1.empty',
  'apiErrors.gstReturnOwnerRequired',
  'apiErrors.gstReturnOwnerOrManagerRequired',
  'apiErrors.gstReturnPeriodInvalid',
  'apiErrors.gstReturnReturnTypeInvalid',
  'apiErrors.gstReturnNotApplicable',
  'apiErrors.gstReturnFiguresUnavailable',
  'apiErrors.gstReturnBusy',
  'apiErrors.gstReturnDocumentInFiledReturn',
  'apiErrors.gstReturnPostingMonthFiled',
  'apiErrors.gstReturnOperationKeyRequired',
  'apiErrors.gstReturnAlreadyFiled',
  'apiErrors.gstReturnPeriodNotEnded',
  'apiErrors.gstReturnNotPrepared',
  'apiErrors.gstReturnFiguresChanged',
  'apiErrors.gstReturnArnInvalid',
  'apiErrors.gstReturnFiledOnInvalid',
  'apiErrors.gstReturnGstr1BlockingIssues',
  'apiErrors.gstReturnPeriodTooLong',
  'apiErrors.gstReturnNotRegularTaxpayer',
  'apiErrors.exportReadLimitExceeded',
  'apiErrors.exportRowLimitExceeded',
  'apiErrors.exportUnsupportedFormat',
] as const;

describe('GST returns feature i18n coverage', () => {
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

  it.each(allLocales)('%s defines every GST returns and API error key', (code, locale) => {
    expect(leaves(locale['gstReturns']).sort()).toEqual(leaves(en.gstReturns).sort());
    const required = [
      ...REQUIRED_GST_RETURN_KEYS,
      ...Object.values(GSTR2B_ERROR_CODES),
      ...leaves(en.gstReturns.gstr2b, 'gstReturns.gstr2b'),
      ...leaves(en.gstReturns.gstr3b, 'gstReturns.gstr3b'),
    ];
    for (const key of required) {
      const value = resolve(locale, key);
      expect(typeof value, `${code} missing ${key}`).toBe('string');
      expect((value as string).trim().length, `${code} empty ${key}`).toBeGreaterThan(0);
    }
  });
});
