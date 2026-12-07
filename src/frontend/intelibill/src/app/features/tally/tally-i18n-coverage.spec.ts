import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

import { SUPPORTED_LANGUAGES } from '../../core/i18n/language.constants';
import { MAPPING_GROUPS, TAX_HEADS } from './models/tally-mapping-defaults';
import {
  TALLY_EXPORT_SCOPES, TALLY_INVOICE_MODES, TALLY_SALES_LEDGER_MODES, TALLY_VOUCHER_TYPES, TALLY_WALK_IN_MODES,
} from './models/tally.models';

describe('Tally i18n', () => {
  const required: Record<string, readonly string[]> = {
    tabs: ['export', 'history', 'settings'],
    scopes: [...TALLY_EXPORT_SCOPES, 'OpeningBalances'],
    modes: ['OnlyNew', 'Full'],
    profile: [...TALLY_INVOICE_MODES, ...TALLY_WALK_IN_MODES, ...TALLY_SALES_LEDGER_MODES],
    voucherTypes: TALLY_VOUCHER_TYPES,
    'mapping.role': Object.values(MAPPING_GROUPS).flat(),
    'mapping.groups': [...Object.keys(MAPPING_GROUPS), 'other'],
    'mapping.heads': TAX_HEADS,
  };

  it.each(SUPPORTED_LANGUAGES)('%s covers all dynamic Tally labels', locale => {
    const data: unknown = JSON.parse(readFileSync(resolve('public/assets/i18n', locale + '.json'), 'utf8'));
    for (const [group, keys] of Object.entries(required)) {
      for (const key of keys) {
        const path = `tally.${group}.${key}`;
        expect(lookup(data, path), path).toMatch(/\S/);
      }
    }
  });
});

function lookup(data: unknown, path: string): unknown {
  return path.split('.').reduce<unknown>((value, key) =>
    value && typeof value === 'object' ? (value as Record<string, unknown>)[key] : undefined, data);
}
