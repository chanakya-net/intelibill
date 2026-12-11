import type { Signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { type AbstractControl, type ValidationErrors, type ValidatorFn, Validators } from '@angular/forms';
import type { TranslocoService } from '@jsverse/transloco';
import { map } from 'rxjs';

import { InputValidators } from '../../../../shared/forms/input-validation';
import { GST_STATES } from '../../../../shared/gst/gst-state-codes';
import type {
  AttestedEInvoiceStatus,
  CreateShopTaxProfileRequest,
  DeclarableTaxRegime,
  ShopTaxProfileDto,
} from '../../services/shop.service';

// The GST registration fields shared by the create-shop overlay and the manage-shop tax profile section. The GSTIN
// control itself is `gstNumber`: on a new shop it travels as the request's top-level GSTIN.

export type TaxRegimeSelection = DeclarableTaxRegime | '';
export type EInvoiceStatusSelection = AttestedEInvoiceStatus | '';

export const DEFAULT_INVOICE_SERIES_CODE = 'A';
export const DEFAULT_CREDIT_NOTE_SERIES_CODE = 'CN';
export const LEGAL_NAME_MAX_LENGTH = 200;
const INVOICE_SERIES_CODE_PATTERN = /^[A-Z0-9]{1,4}$/i;

export interface TaxRegimeOption {
  readonly value: DeclarableTaxRegime;
  readonly labelKey: string;
  readonly descriptionKey: string;
}

export const TAX_REGIME_OPTIONS: readonly TaxRegimeOption[] = [
  {
    value: 'Unregistered',
    labelKey: 'shops.taxProfile.regimes.unregistered',
    descriptionKey: 'shops.taxProfile.regimeDescriptions.unregistered',
  },
  {
    value: 'Composition',
    labelKey: 'shops.taxProfile.regimes.composition',
    descriptionKey: 'shops.taxProfile.regimeDescriptions.composition',
  },
  {
    value: 'Regular',
    labelKey: 'shops.taxProfile.regimes.regular',
    descriptionKey: 'shops.taxProfile.regimeDescriptions.regular',
  },
];

const STATE_ABBREVIATIONS: Readonly<Record<string, string>> = {
  jk: '01',
  hp: '02',
  pb: '03',
  ch: '04',
  uk: '05',
  ut: '05',
  hr: '06',
  dl: '07',
  rj: '08',
  up: '09',
  br: '10',
  sk: '11',
  ar: '12',
  nl: '13',
  mn: '14',
  mz: '15',
  tr: '16',
  ml: '17',
  as: '18',
  wb: '19',
  jh: '20',
  od: '21',
  or: '21',
  cg: '22',
  mp: '23',
  gj: '24',
  mh: '27',
  ka: '29',
  ga: '30',
  ld: '31',
  kl: '32',
  tn: '33',
  py: '34',
  an: '35',
  tg: '36',
  ts: '36',
  ap: '37',
  la: '38',
};

/** Resolves a free-text state name or 2-letter postal abbreviation to its 2-digit GST state code. */
export function matchGstStateCode(rawState: string | null | undefined): string | null {
  const normalized = (rawState ?? '').trim().toLowerCase();
  if (!normalized) {
    return null;
  }
  const byAbbrev = STATE_ABBREVIATIONS[normalized];
  if (byAbbrev) {
    return byAbbrev;
  }
  const byName = GST_STATES.find(
    (state) => state.name.toLowerCase() === normalized || state.code === normalized,
  );
  return byName?.code ?? null;
}

export const E_INVOICE_STATUS_OPTIONS: readonly { readonly value: AttestedEInvoiceStatus; readonly labelKey: string }[] = [
  { value: 'BelowThreshold', labelKey: 'shops.taxProfile.eInvoiceStatuses.belowThreshold' },
  { value: 'Exempt', labelKey: 'shops.taxProfile.eInvoiceStatuses.exempt' },
  { value: 'Required', labelKey: 'shops.taxProfile.eInvoiceStatuses.required' },
];

export type LabelledOption<T> = T & { readonly label: string };

/**
 * Options carrying their label in the active language. PrimeNG names the combobox and each option from
 * `optionLabel`, so a translation key there would be read aloud. Must be called in an injection context.
 */
export function translatedOptions<T extends { readonly labelKey: string }>(
  transloco: TranslocoService,
  options: readonly T[],
): Signal<LabelledOption<T>[]> {
  const label = (): LabelledOption<T>[] => options.map((option) => ({ ...option, label: transloco.translate(option.labelKey) }));
  return toSignal(transloco.selectTranslation().pipe(map(label)), { initialValue: label() });
}

export interface TaxProfileFormValue {
  readonly legalName: string;
  readonly stateCode: string;
  readonly taxRegime: TaxRegimeSelection;
  readonly eInvoiceStatus: EInvoiceStatusSelection;
  readonly invoiceSeriesCode: string;
  readonly creditNoteSeriesCode?: string;
}

/** Control definitions for `FormBuilder.nonNullable.group`; pair them with {@link taxRegistrationValidator}. */
export function createTaxProfileControls() {
  return {
    legalName: ['', InputValidators.optionalText(LEGAL_NAME_MAX_LENGTH)],
    stateCode: ['', Validators.required],
    taxRegime: ['' as TaxRegimeSelection, Validators.required],
    eInvoiceStatus: ['' as EInvoiceStatusSelection],
    invoiceSeriesCode: [
      DEFAULT_INVOICE_SERIES_CODE,
      [Validators.maxLength(4), Validators.pattern(INVOICE_SERIES_CODE_PATTERN)],
    ],
    creditNoteSeriesCode: [
      DEFAULT_CREDIT_NOTE_SERIES_CODE,
      [Validators.maxLength(4), Validators.pattern(INVOICE_SERIES_CODE_PATTERN)],
    ],
  };
}

/** Form values for a declared profile; an undeclared one starts empty with the default series. */
export function taxProfileFormValue(profile: ShopTaxProfileDto | undefined): TaxProfileFormValue {
  const regime = profile?.taxRegime;
  const eInvoice = profile?.eInvoiceStatus;
  return {
    legalName: profile?.legalName ?? '',
    stateCode: profile?.stateCode ?? '',
    taxRegime: regime && regime !== 'NotDeclared' ? regime : '',
    eInvoiceStatus: eInvoice && eInvoice !== 'NotAttested' ? eInvoice : '',
    invoiceSeriesCode: profile?.invoiceSeriesCode || DEFAULT_INVOICE_SERIES_CODE,
    creditNoteSeriesCode: profile?.creditNoteSeriesCode || DEFAULT_CREDIT_NOTE_SERIES_CODE,
  };
}

/**
 * The rules that tie the regime to the GSTIN, e-invoicing answer and series codes: a regular or composition shop
 * needs a GSTIN from the chosen state, an unregistered shop must not have one, a regular shop must say whether
 * e-invoicing applies, and the invoice and credit note series codes must differ.
 */
export function taxRegistrationValidator(): ValidatorFn {
  const stateMatch = InputValidators.gstinMatchesState('gstNumber', 'stateCode');
  return (group: AbstractControl): ValidationErrors | null => {
    const regime = group.get('taxRegime')?.value as TaxRegimeSelection;
    const gstin = String(group.get('gstNumber')?.value ?? '').trim();
    const eInvoice = group.get('eInvoiceStatus')?.value as EInvoiceStatusSelection;
    const errors: ValidationErrors = {};
    if (seriesMatch(group)) {
      errors['seriesCodesMustDiffer'] = true;
    }

    if (regime === 'Unregistered') {
      if (gstin) {
        errors['gstinNotAllowed'] = true;
      }
      return Object.keys(errors).length ? errors : null;
    }

    if (regime === 'Regular' || regime === 'Composition') {
      Object.assign(errors, gstin ? stateMatch(group) : { gstinRequired: true });
      if (regime === 'Regular' && !eInvoice) {
        errors['eInvoiceStatusRequired'] = true;
      }
    }

    return Object.keys(errors).length ? errors : null;
  };
}

function normalizedSeriesOrDefault(raw: unknown, fallback: string): string {
  const trimmed = String(raw ?? '').trim().toUpperCase();
  return trimmed.length > 0 ? trimmed : fallback;
}

export function toCreateShopTaxProfileRequest(value: TaxProfileFormValue): CreateShopTaxProfileRequest {
  const legalName = value.legalName.trim();
  const seriesCode = value.invoiceSeriesCode.trim().toUpperCase();
  const creditNoteSeriesCode = (value.creditNoteSeriesCode ?? '').trim().toUpperCase();
  const regime = value.taxRegime as DeclarableTaxRegime;
  return {
    legalName: legalName.length > 0 ? legalName : null,
    stateCode: value.stateCode,
    taxRegime: regime,
    invoiceSeriesCode: seriesCode.length > 0 ? seriesCode : null,
    creditNoteSeriesCode: creditNoteSeriesCode.length > 0 ? creditNoteSeriesCode : null,
    eInvoiceStatus: regime === 'Regular' && value.eInvoiceStatus ? value.eInvoiceStatus : null,
  };
}

export function toOptionalGstin(value: string): string | null {
  const gstin = value.trim().toUpperCase();
  return gstin.length > 0 ? gstin : null;
}

export function shouldShowGstinField(form: AbstractControl): boolean {
  const regime = form.get('taxRegime')?.value as TaxRegimeSelection;
  if (regime === 'Regular' || regime === 'Composition') {
    return true;
  }
  const gst = String(form.get('gstNumber')?.value ?? '').trim();
  return form.hasError('gstinNotAllowed') || gst.length > 0;
}

export function isInvoiceSeriesExpanded(
  seriesControl: AbstractControl,
  creditNoteSeriesControl?: AbstractControl | null,
): boolean {
  const code = String(seriesControl.value ?? '').trim().toUpperCase();
  const invoiceChanged = seriesControl.invalid || (code.length > 0 && code !== DEFAULT_INVOICE_SERIES_CODE);
  if (!creditNoteSeriesControl) {
    return invoiceChanged;
  }
  const cnCode = String(creditNoteSeriesControl.value ?? '').trim().toUpperCase();
  const creditNoteChanged =
    creditNoteSeriesControl.invalid || (cnCode.length > 0 && cnCode !== DEFAULT_CREDIT_NOTE_SERIES_CODE);
  const seriesConflict = creditNoteSeriesControl.parent?.hasError('seriesCodesMustDiffer') === true;
  return invoiceChanged || creditNoteChanged || seriesConflict;
}

export function applyTaxRegimeChoice(form: AbstractControl, regime: DeclarableTaxRegime): void {
  const regimeControl = form.get('taxRegime');
  regimeControl?.setValue(regime);
  regimeControl?.markAsDirty();
  regimeControl?.markAsTouched();
  if (regime === 'Unregistered') {
    form.get('gstNumber')?.setValue('');
    form.get('eInvoiceStatus')?.setValue('');
  } else if (regime !== 'Regular') {
    form.get('eInvoiceStatus')?.setValue('');
  }
}

function seriesMatch(group: AbstractControl): boolean {
  const invoiceSeries = normalizedSeriesOrDefault(
    group.get('invoiceSeriesCode')?.value,
    DEFAULT_INVOICE_SERIES_CODE,
  );
  const creditNoteSeries = normalizedSeriesOrDefault(
    group.get('creditNoteSeriesCode')?.value,
    DEFAULT_CREDIT_NOTE_SERIES_CODE,
  );
  return invoiceSeries === creditNoteSeries;
}
