import {
  type IbSegmentedOption,
  type IbTableColumn,
  formatZonedInstant,
} from '@intelibill/ui';
import type { TranslocoService } from '@jsverse/transloco';
import type {
  AggregateTurnoverBand,
  GstFilingFrequency,
  GstFilingProfileDto,
  GstFilingProfileRevisionDto,
} from '../../services/shop-gst-filing-profile.models';

export interface GstFilingInForceSummary {
  readonly effectiveMonth: string;
  readonly frequencyKey: string;
  readonly bandKey: string;
  readonly declaredBy: string;
}

export interface GstFilingInitialValues {
  readonly filingFrequency: GstFilingFrequency;
  readonly turnoverBand: AggregateTurnoverBand;
  readonly effectiveMonth: string;
  readonly registrationDate: string;
}

export function buildInForceSummary(
  state: GstFilingProfileDto | null,
): GstFilingInForceSummary | null {
  const inForce = state?.inForceToday;
  if (!inForce) {
    return null;
  }

  return {
    effectiveMonth: effectiveFromToMonth(inForce.effectiveFrom),
    frequencyKey: frequencyLabelKey(inForce.filingFrequency),
    bandKey: turnoverBandLabelKey(inForce.turnoverBand),
    declaredBy: inForce.declaredBy,
  };
}

export function initialFormValuesFromProfile(loaded: GstFilingProfileDto): GstFilingInitialValues {
  if (loaded.inForceToday) {
    return {
      filingFrequency: loaded.inForceToday.filingFrequency,
      turnoverBand: loaded.inForceToday.turnoverBand,
      effectiveMonth: effectiveFromToMonth(loaded.inForceToday.effectiveFrom),
      registrationDate: loaded.registrationDate ?? '',
    };
  }

  return {
    filingFrequency: 'Monthly',
    turnoverBand: 'UpToFiveCrore',
    effectiveMonth: currentMonthInput(),
    registrationDate: loaded.registrationDate ?? '',
  };
}

export const MAX_GST_FILING_REASON_LENGTH = 500;
export const EARLIEST_GST_REGISTRATION_DATE = '2017-07-01';

const MONTH_PATTERN = /^(\d{4})-(0[1-9]|1[0-2])$/;
const DATE_PREFIX_PATTERN = /^(\d{4}-\d{2})-\d{2}$/;
const QUARTER_START_MONTHS = new Set([1, 4, 7, 10]);

export function monthToEffectiveFrom(monthValue: string): string | null {
  const trimmed = monthValue.trim();
  return MONTH_PATTERN.test(trimmed) ? `${trimmed}-01` : null;
}

export function effectiveFromToMonth(effectiveFrom: string): string {
  const match = DATE_PREFIX_PATTERN.exec(effectiveFrom.trim());
  return match ? match[1] : '';
}

export function isQuarterStartMonth(monthValue: string): boolean {
  const match = MONTH_PATTERN.exec(monthValue.trim());
  return match ? QUARTER_START_MONTHS.has(Number(match[2])) : false;
}

export function isFinancialYearStartMonth(monthValue: string): boolean {
  const match = MONTH_PATTERN.exec(monthValue.trim());
  return match ? Number(match[2]) === 4 : false;
}

export function currentMonthInput(now: Date = new Date()): string {
  const year = now.getFullYear();
  const month = String(now.getMonth() + 1).padStart(2, '0');
  return `${year}-${month}`;
}

export function frequencyLabelKey(frequency: GstFilingFrequency): string {
  return frequency === 'Quarterly'
    ? 'shops.settings.gstFiling.frequencyQuarterly'
    : 'shops.settings.gstFiling.frequencyMonthly';
}

export function turnoverBandLabelKey(band: AggregateTurnoverBand): string {
  return band === 'AboveFiveCrore'
    ? 'shops.settings.gstFiling.bandAboveFiveCrore'
    : 'shops.settings.gstFiling.bandUpToFiveCrore';
}

export function buildTurnoverBandOptions(
  transloco: TranslocoService,
): readonly IbSegmentedOption<AggregateTurnoverBand>[] {
  return [
    {
      value: 'UpToFiveCrore',
      label: transloco.translate('shops.settings.gstFiling.bandUpToFiveCrore'),
    },
    {
      value: 'AboveFiveCrore',
      label: transloco.translate('shops.settings.gstFiling.bandAboveFiveCrore'),
    },
  ];
}

export function buildGstFilingHistoryColumns(
  transloco: TranslocoService,
  lang: string,
): readonly IbTableColumn<GstFilingProfileRevisionDto>[] {
  return [
    {
      id: 'revision',
      header: transloco.translate('shops.settings.gstFiling.revision'),
      cell: (row) => `#${row.revision}`,
    },
    {
      id: 'effectiveFrom',
      header: transloco.translate('shops.settings.gstFiling.effectiveFrom'),
      cell: (row) => effectiveFromToMonth(row.effectiveFrom),
    },
    {
      id: 'frequency',
      header: transloco.translate('shops.settings.gstFiling.frequency'),
      cell: (row) => transloco.translate(frequencyLabelKey(row.filingFrequency)),
    },
    {
      id: 'turnoverBand',
      header: transloco.translate('shops.settings.gstFiling.turnoverBand'),
      cell: (row) => transloco.translate(turnoverBandLabelKey(row.turnoverBand)),
    },
    {
      id: 'declaredBy',
      header: transloco.translate('shops.settings.gstFiling.declaredBy'),
      cell: (row) => row.declaredBy,
    },
    {
      id: 'declaredAt',
      header: transloco.translate('shops.settings.gstFiling.declaredAt'),
      cell: (row) =>
        formatZonedInstant(row.declaredAt, {
          locale: lang || 'en-IN',
          timeZone: 'Asia/Kolkata',
          zoneLabel: 'IST',
        }) ?? row.declaredAt,
    },
    {
      id: 'reason',
      header: transloco.translate('shops.settings.gstFiling.reason'),
      cell: (row) => row.reason,
    },
  ];
}
