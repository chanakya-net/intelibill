import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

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
import {
  KNOWN_AUDIT_ACTOR_KINDS,
  KNOWN_AUDIT_ACTOR_ROLES,
  KNOWN_AUDIT_CATEGORIES,
  KNOWN_AUDIT_CHANGE_FIELDS,
  KNOWN_AUDIT_DETAIL_FIELDS,
  KNOWN_AUDIT_FIELD_VALUES,
  auditActionKey,
  auditActorKindKey,
  auditActorRoleKey,
  auditCategoryKey,
  auditChangeFieldKey,
  auditDetailFieldKey,
  auditEntityTypeKey,
} from './state/audit-labels.util';
import { KNOWN_AUDIT_ACTIONS, KNOWN_AUDIT_ENTITY_TYPES } from './state/audit.models';

type LocaleDict = Record<string, unknown>;

const ALL_LOCALES: ReadonlyArray<readonly [string, LocaleDict]> = [
  ['en-IN', en],
  ['bn-IN', bn],
  ['gu-IN', gu],
  ['hi-IN', hi],
  ['kn-IN', kn],
  ['ml-IN', ml],
  ['mr-IN', mr],
  ['ta-IN', ta],
  ['te-IN', te],
];

const NON_ENGLISH_LOCALES = ALL_LOCALES.filter(([name]) => name !== 'en-IN');

const CORE_AUDIT_WIRING_KEYS: readonly string[] = [
  'shell.auditLog',
  'common.actions',
  'notifications.export.kinds.AuditSearch',
  'notifications.export.status.Queued',
  'notifications.export.status.Running',
  'notifications.export.status.Completed',
  'notifications.export.status.Failed',
  'notifications.export.status.Expired',
  'apiErrors.auditWindowExceeded',
  'apiErrors.auditSearchRangeTooLarge',
  'apiErrors.auditRecordingUnavailable',
  'apiErrors.auditOwnerOnly',
  'apiErrors.auditInvalidCursor',
  'apiErrors.auditInvalidDateRange',
  'apiErrors.auditArchiveNotConfigured',
];

// Angular's test builder bundles specs into shared chunks, so import.meta.url does not point at this
// folder in a full run; resolve from the project root as the other i18n specs do.
const AUDIT_FEATURE_DIR = join(process.cwd(), 'src/app/features/audit');

const KEY_PREFIXES = ['audit.', 'apiErrors.', 'notifications.', 'shell.', 'common.'] as const;
const STATIC_KEY_REGEX = /['"]([a-z][a-zA-Z0-9]*\.[a-zA-Z0-9_.]+)['"]/g;

function entries(object: Record<string, unknown>, prefix = ''): Array<[string, string]> {
  return Object.entries(object).flatMap(([key, value]) => {
    const path = prefix + key;
    return typeof value === 'string'
      ? [[path, value]]
      : entries(value as Record<string, unknown>, `${path}.`);
  });
}

function lookupKey(locale: LocaleDict, key: string): string | undefined {
  let current: unknown = locale;
  for (const segment of key.split('.')) {
    if (!current || typeof current !== 'object' || !(segment in current)) {
      return undefined;
    }
    current = (current as Record<string, unknown>)[segment];
  }
  return typeof current === 'string' ? current : undefined;
}

function collectFeatureSourceFiles(dir: string): string[] {
  const results: string[] = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const fullPath = join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...collectFeatureSourceFiles(fullPath));
    } else if (
      (entry.name.endsWith('.html') || entry.name.endsWith('.ts')) &&
      !entry.name.endsWith('.spec.ts')
    ) {
      results.push(fullPath);
    }
  }
  return results;
}

function extractStaticKeysFromAuditFeature(): string[] {
  const found = new Set<string>();
  for (const filePath of collectFeatureSourceFiles(AUDIT_FEATURE_DIR)) {
    const content = readFileSync(filePath, 'utf8');
    for (const match of content.matchAll(STATIC_KEY_REGEX)) {
      const candidate = match[1];
      if (KEY_PREFIXES.some((prefix) => candidate.startsWith(prefix))) {
        found.add(candidate);
      }
    }
  }
  return Array.from(found).sort();
}

function collectDynamicAuditKeys(): string[] {
  return [
    ...KNOWN_AUDIT_ACTIONS.map(auditActionKey),
    ...KNOWN_AUDIT_ENTITY_TYPES.map(auditEntityTypeKey),
    ...KNOWN_AUDIT_CATEGORIES.map(auditCategoryKey),
    ...KNOWN_AUDIT_ACTOR_KINDS.map(auditActorKindKey),
    ...KNOWN_AUDIT_ACTOR_ROLES.map(auditActorRoleKey),
    ...KNOWN_AUDIT_DETAIL_FIELDS.map(auditDetailFieldKey),
    ...KNOWN_AUDIT_CHANGE_FIELDS.map(auditChangeFieldKey),
    ...KNOWN_AUDIT_FIELD_VALUES.map((value) => `audit.fieldValues.${value}`),
  ];
}

describe('audit log translations', () => {
  it.each(NON_ENGLISH_LOCALES)(
    '%s translates all audit keys, preserves interpolation parameters, and has no English fallbacks',
    (_localeName, locale) => {
      const expected = Object.fromEntries(entries({ audit: en.audit }));
      const localized = Object.fromEntries(
        entries({ audit: (locale as Pick<typeof en, 'audit'>).audit }),
      );

      expect(Object.keys(localized).sort()).toEqual(Object.keys(expected).sort());
      for (const [key, value] of Object.entries(localized)) {
        expect(value.trim(), key).not.toBe('');
        expect(value, key).not.toBe(expected[key]);
        expect(value.match(/{{\s*\w+\s*}}/g)?.sort(), key).toEqual(
          expected[key].match(/{{\s*\w+\s*}}/g)?.sort(),
        );
      }
    },
  );

  it('maps every known action, entity type, category, actor kind, role, detail field, change field, and value to a key', () => {
    const dynamicKeys = collectDynamicAuditKeys();
    expect(dynamicKeys.every((key) => key.startsWith('audit.'))).toBe(true);
    expect(KNOWN_AUDIT_ACTIONS).toHaveLength(110);
    expect(KNOWN_AUDIT_ENTITY_TYPES).toHaveLength(56);
    expect(KNOWN_AUDIT_ACTOR_ROLES).toHaveLength(4);
    expect(KNOWN_AUDIT_DETAIL_FIELDS).toHaveLength(219);
    expect(KNOWN_AUDIT_CHANGE_FIELDS).toHaveLength(81);
    expect(KNOWN_AUDIT_FIELD_VALUES).toHaveLength(181);
  });

  it('does not use raw HTML datalist comboboxes that leak backend codes in audit templates', () => {
      const templates = collectFeatureSourceFiles(AUDIT_FEATURE_DIR).filter((file) => file.endsWith('.html'));
    expect(templates.length).toBeGreaterThan(0);

    for (const templatePath of templates) {
      const html = readFileSync(templatePath, 'utf8');
      expect(html, templatePath).not.toMatch(/<datalist\b/i);
    }
  });

  it.each(ALL_LOCALES)(
    '%s resolves every static, dynamic, and core audit wiring translation key',
    (localeName, locale) => {
      const staticKeys = extractStaticKeysFromAuditFeature();
      expect(staticKeys.length).toBeGreaterThan(20);

      const allKeys = Array.from(
        new Set([...staticKeys, ...collectDynamicAuditKeys(), ...CORE_AUDIT_WIRING_KEYS]),
      ).sort();

      for (const key of allKeys) {
        const value = lookupKey(locale, key);
        expect(value?.trim(), `${localeName}:${key}`).toBeTruthy();
        if (localeName !== 'en-IN') {
          expect(value, `${localeName}:${key} should not fall back to en-IN`).not.toBe(
            lookupKey(en, key),
          );
        }
      }
    },
  );
});
