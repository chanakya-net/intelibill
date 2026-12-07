import { readFileSync } from 'node:fs';
import { join } from 'node:path';

import { describe, expect, it } from 'vitest';

import { SUPPLIER_GST_ERROR_KEYS } from '../../core/i18n/api-error-message.service';
import { SUPPORTED_LANGUAGES } from '../../core/i18n/language.constants';

const REQUIRED_SUPPLIER_KEYS = ['balanceDue', 'all', 'goodsReceived', 'payments'] as const;

describe('Supplier i18n coverage', () => {
  it('defines the ledger control keys in every supported locale', () => {
    for (const locale of SUPPORTED_LANGUAGES) {
      const localePath = join(process.cwd(), 'public/assets/i18n', `${locale}.json`);
      const translations = JSON.parse(readFileSync(localePath, 'utf-8')) as {
        suppliers: Record<string, unknown>;
      };

      for (const key of REQUIRED_SUPPLIER_KEYS) {
        expect(translations.suppliers[key], `${locale} is missing suppliers.${key}`).toEqual(
          expect.any(String),
        );
        expect(translations.suppliers[key], `${locale} has an empty suppliers.${key}`).not.toBe('');
      }
    }
  });

  it('defines party GST labels and validation messages in all locales', () => {
    const keys = [
      'suppliers.gst.registrationType', 'suppliers.gst.foreignCountry', 'suppliers.gst.chooseState',
      'suppliers.gst.pan', 'suppliers.gst.legalName',
      ...['Regular', 'Composition', 'Unregistered', 'Overseas', 'Sez', 'Uin'].map(type => `suppliers.gst.types.${type}`),
      ...Object.values(SUPPLIER_GST_ERROR_KEYS),
      'customers.gst.registrationType', 'customers.gst.derive', 'customers.gst.uin',
      'errors.customers.gstinNotAllowed', 'errors.customers.registrationTypeInvalid',
      'errors.customers.registrationTypeNeedsGstin', 'errors.customers.uinInvalid',
    ];
    for (const locale of SUPPORTED_LANGUAGES) {
      const file = join(process.cwd(), 'public/assets/i18n', `${locale}.json`);
      const localeData: Record<string, unknown> = JSON.parse(readFileSync(file, 'utf-8'));
      for (const key of keys) {
        const value = key.split('.').reduce<unknown>((node, part) => (node as Record<string, unknown>)?.[part], localeData);
        expect(value, `${locale} lacks ${key}`).toEqual(expect.stringMatching(/\S/u));
      }
    }
  });
});
