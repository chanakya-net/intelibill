import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { TestBed } from '@angular/core/testing';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, describe, expect, it } from 'vitest';
import { ADMIN_DEFAULT_LANGUAGE, ADMIN_SUPPORTED_LANGUAGE_CODES } from '../../core/i18n/admin-languages';
import {
  COVERAGE_EXCEPTION_ACTIVATIONS,
  COVERAGE_EXCEPTION_CONSENT_STATUSES,
  COVERAGE_EXCEPTION_DISPOSITIONS,
  COVERAGE_EXCEPTION_REASONS,
  COVERAGE_EXCEPTION_STATES,
  COVERAGE_TRANSFER_CONSENT_PURPOSES,
  COVERAGE_TRANSFER_CONSENT_STATUSES,
  COVERAGE_TRANSFER_REASONS,
  COVERAGE_TRANSFER_STATES,
  translateExceptionActivation,
  translateExceptionConsent,
  translateExceptionDisposition,
  translateExceptionReason,
  translateExceptionState,
  translateTransferConsentPurpose,
  translateTransferConsentStatus,
  translateTransferReason,
  translateTransferState,
} from './coverage-resolution-codes';

function loadDictionaries(): Record<string, Record<string, unknown>> {
  const langs: Record<string, Record<string, unknown>> = {};
  for (const code of ADMIN_SUPPORTED_LANGUAGE_CODES) {
    langs[code] = JSON.parse(readFileSync(join(process.cwd(), `src/assets/i18n/${code}.json`), 'utf-8'));
  }
  return langs;
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('coverage resolution producer-consumer code mapping', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('maps every known exception and transfer wire code to explicit localized meanings in all nine locales', () => {
    const langs = loadDictionaries();
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs,
          translocoConfig: {
            availableLangs: [...ADMIN_SUPPORTED_LANGUAGE_CODES],
            defaultLang: ADMIN_DEFAULT_LANGUAGE,
            reRenderOnLangChange: true,
          },
          preloadLangs: true,
        }),
      ],
    });
    const transloco = TestBed.inject(TranslocoService);
    type SectionMap = Record<string, Record<string, Record<string, string>>>;
    const enRes = langs[ADMIN_DEFAULT_LANGUAGE]['resolution'] as SectionMap;
    const enExceptions = enRes['coverageExceptions'];
    const enTransfers = enRes['coverageTransfers'];

    for (const locale of ADMIN_SUPPORTED_LANGUAGE_CODES) {
      transloco.setActiveLang(locale);
      const res = langs[locale]['resolution'] as Record<string, Record<string, Record<string, string>>>;
      const ce = res['coverageExceptions'];
      const ct = res['coverageTransfers'];

      for (const code of COVERAGE_EXCEPTION_STATES) {
        const text = translateExceptionState(transloco, code);
        expect(text, `${locale} exception state ${code}`).toBe(ce['states'][code]);
        if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enExceptions['states'][code]);
      }
      for (const code of COVERAGE_EXCEPTION_ACTIVATIONS) {
        const text = translateExceptionActivation(transloco, code);
        expect(text, `${locale} exception activation ${code}`).toBe(ce['activation'][code]);
        if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enExceptions['activation'][code]);
      }
      for (const code of COVERAGE_EXCEPTION_CONSENT_STATUSES) {
        const text = translateExceptionConsent(transloco, code);
        expect(text, `${locale} exception consent ${code}`).toBe(ce['consents'][code]);
        if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enExceptions['consents'][code]);
      }
      for (const code of COVERAGE_EXCEPTION_DISPOSITIONS) {
        const text = translateExceptionDisposition(transloco, code);
        expect(text, `${locale} exception disposition ${code}`).toBe(ce['dispositions'][code]);
        if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enExceptions['dispositions'][code]);
      }
      for (const code of COVERAGE_EXCEPTION_REASONS) {
        const text = translateExceptionReason(transloco, code);
        expect(text, `${locale} exception reason ${code}`).toBe(ce['reasons'][code]);
        if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enExceptions['reasons'][code]);
      }
      verifyTransferLabels(transloco, locale, ct, enTransfers);
    }
  });

  it('uses safe localized fallbacks for unknown future codes across all nine locales without splitting PascalCase English', () => {
    const langs = loadDictionaries();
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs,
          translocoConfig: {
            availableLangs: [...ADMIN_SUPPORTED_LANGUAGE_CODES],
            defaultLang: ADMIN_DEFAULT_LANGUAGE,
            reRenderOnLangChange: true,
          },
          preloadLangs: true,
        }),
      ],
    });
    const transloco = TestBed.inject(TranslocoService);

    for (const locale of ADMIN_SUPPORTED_LANGUAGE_CODES) {
      transloco.setActiveLang(locale);
      const res = langs[locale]['resolution'] as Record<string, Record<string, string>>;
      const ce = res['coverageExceptions'];
      const ct = res['coverageTransfers'];

      expect(translateExceptionState(transloco, 'FutureState')).toBe(`${ce['unknownState']} (FutureState)`);
      expect(translateExceptionActivation(transloco, 'FutureLeg')).toBe(`${ce['unknownActivation']} (FutureLeg)`);
      expect(translateExceptionConsent(transloco, 'FutureConsent')).toBe(`${ce['unknownConsent']} (FutureConsent)`);
      expect(translateExceptionDisposition(transloco, 'FutureMode')).toBe(`${ce['unknownDisposition']} (FutureMode)`);
      expect(translateExceptionReason(transloco, 'FutureReason')).toBe(ce['unknownReason']);
      expect(translateTransferState(transloco, 'FutureTransferState')).toBe(`${ct['unknownState']} (FutureTransferState)`);
      expect(translateTransferConsentPurpose(transloco, 'FutureRole')).toBe(`${ct['unknownConsentPurpose']} (FutureRole)`);
      expect(translateTransferConsentStatus(transloco, 'FutureStatus')).toBe(`${ct['unknownConsentStatus']} (FutureStatus)`);
      expect(translateTransferReason(transloco, 'FutureTransferHold')).toBe(ct['unknownReason']);
      expect(translateTransferReason(transloco, 'FutureTransferHold')).not.toContain('Future Transfer Hold');
    }
  });
});

function verifyTransferLabels(
  transloco: TranslocoService,
  locale: string,
  ct: Record<string, Record<string, string>>,
  enTransfers: Record<string, Record<string, string>>,
): void {
  for (const code of COVERAGE_TRANSFER_STATES) {
    const text = translateTransferState(transloco, code);
    expect(text, `${locale} transfer state ${code}`).toBe(ct['states'][code]);
    if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enTransfers['states'][code]);
  }
  for (const code of COVERAGE_TRANSFER_CONSENT_PURPOSES) {
    const text = translateTransferConsentPurpose(transloco, code);
    expect(text, `${locale} transfer purpose ${code}`).toBe(ct['consentPurposes'][code]);
    if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enTransfers['consentPurposes'][code]);
  }
  for (const code of COVERAGE_TRANSFER_CONSENT_STATUSES) {
    const text = translateTransferConsentStatus(transloco, code);
    expect(text, `${locale} transfer consent status ${code}`).toBe(ct['consentStatuses'][code]);
    if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enTransfers['consentStatuses'][code]);
  }
  for (const code of COVERAGE_TRANSFER_REASONS) {
    const text = translateTransferReason(transloco, code);
    expect(text, `${locale} transfer reason ${code}`).toBe(ct['reasons'][code]);
    if (locale !== ADMIN_DEFAULT_LANGUAGE) expect(text).not.toBe(enTransfers['reasons'][code]);
  }
}
