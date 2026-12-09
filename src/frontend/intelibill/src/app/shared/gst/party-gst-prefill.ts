import { gstinStateCode } from '../forms/input-validation';
import type { GstLookupResult } from './gst-registration-lookup.models';

export function isInactiveGstStatus(status: string | null | undefined): boolean {
  const normalized = status?.trim().toLowerCase();
  return !!normalized && normalized !== 'active';
}

export function inactiveGstStatusLabel(registration: GstLookupResult | null): string | null {
  const status = registration?.status?.trim();
  return status && isInactiveGstStatus(status) ? status : null;
}

export function isCompositionTaxpayer(label: string | null | undefined): boolean {
  switch (label?.trim().toLowerCase()) {
    case 'composition':
    case 'composition scheme':
    case 'composition taxpayer':
      return true;
    default:
      return false;
  }
}

export function boundedText(value: string | null | undefined, maximumLength: number): string {
  return value?.trim().slice(0, maximumLength) ?? '';
}

export function partyGstPrefill(registration: GstLookupResult) {
  return {
    name: boundedText(registration.tradeName, 180) || boundedText(registration.legalName, 180),
    gstin: registration.gstin,
    address: boundedText(registration.address?.full, 320),
    city: boundedText(registration.address?.city, 120) || boundedText(registration.address?.district, 120),
    pin: boundedText(registration.address?.pincode, 16),
    stateCode: gstinStateCode(registration.gstin) ?? '',
    legalName: boundedText(registration.legalName, 180),
    registrationType: registrationType(registration.taxpayerType),
    inactiveStatus: inactiveGstStatusLabel(registration),
  };
}

function registrationType(label: string | null): 'Regular' | 'Composition' | 'Sez' {
  if (isCompositionTaxpayer(label)) {
    return 'Composition';
  }
  switch (label?.trim().toLowerCase()) {
    case 'sez':
    case 'sez unit':
    case 'sez developer':
      return 'Sez';
    default:
      return 'Regular';
  }
}
