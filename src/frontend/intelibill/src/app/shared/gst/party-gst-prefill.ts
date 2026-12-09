import { gstinStateCode } from '../forms/input-validation';
import type { GstLookupResult } from './gst-registration-lookup.models';

export function partyGstPrefill(registration: GstLookupResult) {
  return {
    name: bounded(registration.tradeName, 180) || bounded(registration.legalName, 180),
    gstin: registration.gstin,
    address: bounded(registration.address?.full, 320),
    city: bounded(registration.address?.city, 120) || bounded(registration.address?.district, 120),
    pin: bounded(registration.address?.pincode, 16),
    stateCode: gstinStateCode(registration.gstin) ?? '',
    legalName: bounded(registration.legalName, 180),
    registrationType: registrationType(registration.taxpayerType),
  };
}

function registrationType(label: string | null): 'Regular' | 'Composition' | 'Sez' {
  switch (label?.trim().toLowerCase()) {
    case 'composition':
    case 'composition taxpayer':
      return 'Composition';
    case 'sez':
    case 'sez unit':
    case 'sez developer':
      return 'Sez';
    default:
      return 'Regular';
  }
}

function bounded(value: string | null | undefined, maximumLength: number): string {
  return value?.trim().slice(0, maximumLength) ?? '';
}
