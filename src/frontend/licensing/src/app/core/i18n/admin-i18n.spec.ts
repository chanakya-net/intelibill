import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { ADMIN_DEFAULT_LANGUAGE, ADMIN_SUPPORTED_LANGUAGE_CODES } from './admin-languages';

type Node = Record<string, unknown>;

function flatten(node: unknown, prefix = ''): Record<string, string> {
  if (typeof node === 'string') return { [prefix]: node };
  if (!node || typeof node !== 'object' || Array.isArray(node)) return {};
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

    for (const code of ADMIN_SUPPORTED_LANGUAGE_CODES) {
      const current = read(code);
      expect(Object.keys(current).sort(), `${code} key mismatch`).toEqual(baseKeys);
      for (const key of baseKeys) {
        expect(current[key].trim().length, `${code}:${key} empty`).toBeGreaterThan(0);
        expect(placeholders(current[key]), `${code}:${key} placeholders`).toEqual(placeholders(base[key]));
      }
    }
  });
});
