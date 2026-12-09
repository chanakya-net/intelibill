import { FormBuilder } from '@angular/forms';

import { gstinStateCode, InputValidators } from '../../../shared/forms/input-validation';
import { gstStateName } from '../../../shared/gst/gst-state-codes';
import type { ShopGstLookupResult } from '../services/shop-gst-lookup.models';
import type { CreateShopRequest } from '../services/shop.service';
import {
  createTaxProfileControls,
  taxRegistrationValidator,
  toCreateShopTaxProfileRequest,
  toOptionalGstin,
  type TaxRegimeSelection,
} from './manage-shop/shop-tax-profile-form.helper';

export function createShopForm(builder: FormBuilder) {
  return builder.nonNullable.group(
    {
      name: ['', InputValidators.requiredText(120)],
      address: ['', InputValidators.requiredText(320)],
      city: ['', InputValidators.requiredText(120)],
      state: ['', InputValidators.requiredText(120)],
      pincode: ['', InputValidators.requiredText(16)],
      contactPerson: ['', InputValidators.optionalText(120)],
      mobileNumber: ['', InputValidators.optionalText(32)],
      gstNumber: ['', InputValidators.gstin()],
      ...createTaxProfileControls(),
    },
    { validators: taxRegistrationValidator() },
  );
}

export type ShopForm = ReturnType<typeof createShopForm>;

export function isShopTaxComplete(form: ShopForm): boolean {
  const c = form.controls;
  return (
    c.stateCode.valid &&
    c.taxRegime.valid &&
    c.gstNumber.valid &&
    c.legalName.valid &&
    c.invoiceSeriesCode.valid &&
    c.creditNoteSeriesCode.valid &&
    !form.errors
  );
}

export function createShopPayload(form: ShopForm, matchingLookup: ShopGstLookupResult | null): CreateShopRequest {
  const values = form.getRawValue();
  return {
    name: values.name.trim(),
    address: values.address.trim(),
    city: values.city.trim(),
    state: values.state.trim(),
    pincode: values.pincode.trim(),
    contactPerson: values.contactPerson.trim() || undefined,
    mobileNumber: values.mobileNumber.trim() || undefined,
    gstNumber: toOptionalGstin(values.gstNumber) ?? undefined,
    taxProfile: toCreateShopTaxProfileRequest(values),
    ...(matchingLookup ? { gstLookupId: matchingLookup.lookupId } : {}),
  };
}

/** Clear untouched provider values when the owner chooses manual entry or no GST. */
export function discardGstPrefill(form: ShopForm): void {
  const controls = form.controls;
  const fields = ['name', 'address', 'city', 'state', 'pincode', 'legalName', 'stateCode', 'gstNumber', 'taxRegime'] as const;
  for (const field of fields) {
    if (!controls[field].dirty) {
      controls[field].reset();
    }
  }
  if (!toOptionalGstin(controls.gstNumber.value)) {
    controls.eInvoiceStatus.reset();
  }
}

/** A refreshed record keeps edits only when they belong to the same looked-up registration. */
export function prefillShopFromGst(
  form: ShopForm,
  registration: ShopGstLookupResult,
  previousGstin: string | null,
): void {
  const controls = form.controls;
  const { address, gstin, legalName, tradeName } = registration;
  const refreshesSameRegistration = previousGstin === gstin;
  const stateCode = gstinStateCode(gstin) ?? '';
  const stateName = gstStateName(stateCode);
  const prefill = {
    name: tradeName?.trim() || legalName?.trim() || '',
    address: address?.full?.trim() ?? '',
    city: address?.city?.trim() ?? '',
    state: address?.state?.trim() || stateName || '',
    pincode: address?.pincode?.trim() ?? '',
    legalName: legalName?.trim() ?? '',
  };
  for (const field of Object.keys(prefill) as (keyof typeof prefill)[]) {
    if (!refreshesSameRegistration || !controls[field].dirty) {
      controls[field].reset(prefill[field]);
    }
  }

  if (previousGstin && !refreshesSameRegistration) {
    controls.contactPerson.reset();
    controls.mobileNumber.reset();
  }

  const keepTaxChoices = refreshesSameRegistration && toOptionalGstin(controls.gstNumber.value) === gstin;
  controls.gstNumber.reset(gstin);
  controls.stateCode.reset(stateCode);
  if (!keepTaxChoices || !controls.taxRegime.dirty) {
    controls.taxRegime.reset(gstTaxRegime(registration));
  }
  if (!keepTaxChoices) {
    controls.eInvoiceStatus.reset();
  }
}

function gstTaxRegime(registration: ShopGstLookupResult): TaxRegimeSelection {
  const status = registration.status?.trim().toLowerCase();
  if (status !== 'active') {
    return '';
  }

  switch (registration.taxpayerType?.trim().toLowerCase()) {
    case 'regular':
      return 'Regular';
    case 'composition':
    case 'composition scheme':
      return 'Composition';
    default:
      return '';
  }
}
