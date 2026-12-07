import { describe, expect, it } from 'vitest';
import en from '../../../../public/assets/i18n/en-IN.json';
import bn from '../../../../public/assets/i18n/bn-IN.json';
import gu from '../../../../public/assets/i18n/gu-IN.json';
import hi from '../../../../public/assets/i18n/hi-IN.json';
import kn from '../../../../public/assets/i18n/kn-IN.json';
import ml from '../../../../public/assets/i18n/ml-IN.json';
import mr from '../../../../public/assets/i18n/mr-IN.json';
import ta from '../../../../public/assets/i18n/ta-IN.json';
import te from '../../../../public/assets/i18n/te-IN.json';

function entries(object: Record<string, unknown>, prefix = ''): Array<[string, string]> {
  return Object.entries(object).flatMap(([key, value]) => {
    const path = prefix + key;
    return typeof value === 'string' ? [[path, value]] : entries(value as Record<string, unknown>, path + '.');
  });
}

describe('supplier bill translations', () => {
  it.each([bn, gu, hi, kn, ml, mr, ta, te])('translates all supplier bill keys with their parameter names', (locale) => {
    const expected = featureEntries(en);
    const localized = featureEntries(locale);
    expect(Object.keys(localized).sort()).toEqual(Object.keys(expected).sort());
    for (const [key, value] of Object.entries(localized)) {
      expect(value.trim()).not.toBe('');
      expect(value.match(/{{\w+}}/g)?.sort()).toEqual(expected[key].match(/{{\w+}}/g)?.sort());
    }
  });
});

function featureEntries(locale: Pick<typeof en, 'supplierBills' | 'expenseGst' | 'supplierReturnGst'>) {
  const { supplierBills, expenseGst, supplierReturnGst } = locale;
  return Object.fromEntries(entries({ supplierBills, expenseGst, supplierReturnGst }));
}
