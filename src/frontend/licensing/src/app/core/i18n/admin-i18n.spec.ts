import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { basisLabels } from '../../features/accounts/account-status-api.service';
import { COVERAGE_RESOLUTION_REQUIRED_KEYS } from '../../features/coverage-exceptions/coverage-resolution-codes';
import { ADMIN_DEFAULT_LANGUAGE, ADMIN_SUPPORTED_LANGUAGE_CODES } from './admin-languages';

type Node = Record<string, unknown>;

const APPEARANCE_REQUIRED_KEYS = [
  'console.shell.themeAppearance',
  'console.shell.themePalette',
  'console.shell.themeLabel',
  'console.shell.themeLight',
  'console.shell.themeDark',
  'console.shell.themeSystem',
  'console.shell.themeCycle',
] as const;

const APPEARANCE_LOCALIZED_KEYS = [
  'console.shell.themeAppearance',
  'console.shell.themePalette',
] as const;

const ENFORCEMENT_REQUIRED_KEYS = [
  'resolution.account.observeOnlyNotice',
  'resolution.account.enforcedNotice',
  'resolution.account.enforcement',
  'resolution.account.enforced',
  'resolution.account.observeOnly',
  'resolution.account.enforcementActivatedAt',
  'reporting.enforcement',
  'reporting.enforced',
  'reporting.observeOnly',
  'reporting.enforcementActivatedAt',
  'reporting.accountEnforced',
  'reporting.accountObserveOnly',
] as const;

const CATALOGUE_PUBLICATION_REQUIRED_KEYS = [
  'catalogue.publication.heading',
  'catalogue.publication.otpLabel',
  'catalogue.publication.otpHint',
  'catalogue.publication.confirmAction',
  'catalogue.publication.errors.mfaInvalidProof',
  'catalogue.publication.errors.mfaThrottled',
  'catalogue.publication.errors.mfaKeyUnavailable',
  'catalogue.publication.errors.mfaUnavailable',
  'catalogue.publication.errors.recentMfa',
  'catalogue.publication.errors.notApproved',
  'catalogue.publication.errors.conflict',
] as const;

const REMOVED_LEGACY_KEYS = [
  'reporting.value.Transition',
  'reporting.value.transition',
  'reporting.value.TransitionCoverageStarts',
  'resolution.account.bases.Transition',
] as const;

function flatten(node: unknown, prefix = ''): Record<string, string> {
  if (typeof node === 'string')
    return { [prefix]: node };
  if (!node || typeof node !== 'object' || Array.isArray(node))
    return {};
  const entries: Record<string, string> = {};
  for (const [key, value] of Object.entries(node as Node)) {
    Object.assign(entries, flatten(value, prefix ? `${prefix}.${key}` : key));
  }
  return entries;
}

function placeholders(text: string): string[] {
  return [...text.matchAll(/\{\{\s*([^}\s]+)\s*\}\}/g)].map((match) => match[1]).sort();
}

describe('admin i18n dictionary parity', () => {
  it('keeps all keys and placeholders aligned across all nine shipped locales with non-empty translations', () => {
    const read = (code: string) =>
      flatten(JSON.parse(readFileSync(join(process.cwd(), `src/assets/i18n/${code}.json`), 'utf-8')));
    const base = read(ADMIN_DEFAULT_LANGUAGE);
    const baseKeys = Object.keys(base).sort();
    expect(baseKeys.some((key) => key.startsWith('resolution.'))).toBe(true);
    for (const key of [
      ...COVERAGE_RESOLUTION_REQUIRED_KEYS,
      ...APPEARANCE_REQUIRED_KEYS,
      ...ENFORCEMENT_REQUIRED_KEYS,
      ...CATALOGUE_PUBLICATION_REQUIRED_KEYS,
    ]) {
      expect(base[key], `${ADMIN_DEFAULT_LANGUAGE} missing required key ${key}`).toBeTruthy();
    }
    for (const legacy of REMOVED_LEGACY_KEYS) {
      expect(base[legacy], `${ADMIN_DEFAULT_LANGUAGE} still defines legacy key ${legacy}`).toBeUndefined();
    }
    expect(basisLabels['Transition']).toBeUndefined();

    for (const code of ADMIN_SUPPORTED_LANGUAGE_CODES) {
      const current = read(code);
      expect(Object.keys(current).sort(), `${code} key mismatch`).toEqual(baseKeys);
      for (const key of baseKeys) {
        expect(current[key].trim().length, `${code}:${key} empty`).toBeGreaterThan(0);
        expect(placeholders(current[key]), `${code}:${key} placeholders`).toEqual(placeholders(base[key]));
      }
      if (code !== ADMIN_DEFAULT_LANGUAGE) {
        for (const key of [
          ...COVERAGE_RESOLUTION_REQUIRED_KEYS,
          ...APPEARANCE_LOCALIZED_KEYS,
          ...ENFORCEMENT_REQUIRED_KEYS,
          ...CATALOGUE_PUBLICATION_REQUIRED_KEYS,
        ]) {
          expect(current[key], `${code}:${key} copied English`).not.toBe(base[key]);
        }
      }
      expect(current['resolution.account.zoneNote'], `${code} zoneNote must name Asia/Kolkata (IST, UTC+05:30)`)
        .toContain('Asia/Kolkata (IST, UTC+05:30)');
      expect(current['resolution.account.zoneNote'], `${code} zoneNote must not claim every deadline ends access`)
        // eslint-disable-next-line max-len -- Keep all locale alternatives in the same literal regex.
        .not.toMatch(/end of access|पहुँच की सटीक समाप्ति|ಪ್ರವೇಶದ ನಿಖರ ಅಂತ್ಯ|ആക്‌സസിന്റെ കൃത്യമായ അവസാന|प्रवेशाचा अचूक शेवट|యాక్సెస్ యొక్క ఖచ్చితమైన ముగింపు|অ্যাক্সেসের সঠিক সমাপ্তি|அணுகலின் துல்லியமான முடிவாகும்|ઍક્સેસનો ચોક્કસ અંત/i);
    }
  });
});
