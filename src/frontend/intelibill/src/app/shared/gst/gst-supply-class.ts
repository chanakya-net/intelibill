export type GstSupplyClass = 'Taxable' | 'NilRated' | 'Exempt' | 'NonGst';

export const GST_SUPPLY_CLASSES: readonly GstSupplyClass[] = [
  'Taxable',
  'NilRated',
  'Exempt',
  'NonGst',
];

export type GstCatalogueGap = 'MissingHsn' | 'ShortHsn' | 'ClassRequired';

export interface GstGapCounts {
  readonly missingHsn: number;
  readonly shortHsn: number;
  readonly classRequired: number;
}

export const EMPTY_GST_GAP_COUNTS: GstGapCounts = {
  missingHsn: 0,
  shortHsn: 0,
  classRequired: 0,
};

export type GstTurnoverBand = 'UpToFiveCrore' | 'AboveFiveCrore';

export const HSN_CODE_PATTERN = /^(\d{4}|\d{6}|\d{8})$/;

export function normalizeHsnCode(value: string | null | undefined): string | null {
  const trimmed = value?.trim() ?? '';
  return trimmed.length > 0 ? trimmed : null;
}

export function isWellFormedHsnCode(value: string | null | undefined): boolean {
  const normalized = normalizeHsnCode(value);
  return normalized !== null && HSN_CODE_PATTERN.test(normalized);
}

export function hasAtLeastHsnDigits(
  value: string | null | undefined,
  minimumDigits: number,
): boolean {
  const normalized = normalizeHsnCode(value);
  return normalized !== null && HSN_CODE_PATTERN.test(normalized) && normalized.length >= minimumDigits;
}

export function minimumHsnDigits(
  band: GstTurnoverBand | null | undefined,
  eInvoiceStatus: string | null | undefined,
): number {
  if (band === 'AboveFiveCrore') return 6;
  if (band === 'UpToFiveCrore') return 4;
  return eInvoiceStatus === 'Exempt' ? 6 : 4;
}

export function normalizeSupplyClass(value: unknown): GstSupplyClass {
  if (value === 'NilRated' || value === 'Exempt' || value === 'NonGst' || value === 'Taxable') {
    return value;
  }
  return 'Taxable';
}

export function parseGstCatalogueGap(value: string | null | undefined): GstCatalogueGap | null {
  if (value === 'MissingHsn' || value === 'ShortHsn' || value === 'ClassRequired') {
    return value;
  }
  return null;
}
