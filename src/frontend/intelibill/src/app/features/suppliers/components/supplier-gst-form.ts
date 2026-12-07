import { FormControl, FormGroup } from '@angular/forms';
import type { AddSupplierRequest, Supplier, SupplierRegistrationType } from '../services/supplier.service';
import { gstinStateCode, isValidGstin } from '../../../shared/forms/input-validation';

export const SUPPLIER_REGISTRATION_TYPES: readonly SupplierRegistrationType[] = [
  'Unregistered', 'Regular', 'Composition', 'Sez', 'Overseas',
];

export const OVERSEAS_SUPPLIER_STATE = '96';
const PAN = /^[A-Z]{5}[0-9]{4}[A-Z]$/;

export function supplierNeedsGstin(type: SupplierRegistrationType): boolean {
  return type !== 'Unregistered' && type !== 'Overseas';
}

export function createSupplierGstForm() {
  const form = new FormGroup({
    registrationType: new FormControl<SupplierRegistrationType>('Unregistered', { nonNullable: true }),
    gstin: new FormControl('', { nonNullable: true }),
    stateCode: new FormControl('', { nonNullable: true }),
    pan: new FormControl('', { nonNullable: true }),
    legalName: new FormControl('', { nonNullable: true }),
  });

  form.addValidators(() => {
    const error = supplierGstError(supplierGstRequest(form));
    return error ? { supplierGst: error } : null;
  });

  return form;
}

export type SupplierGstForm = ReturnType<typeof createSupplierGstForm>;

export function patchSupplierGstForm(form: SupplierGstForm, supplier: Supplier): void {
  form.setValue({
    registrationType: supplier.registrationType,
    gstin: supplier.gstin ?? '',
    stateCode: supplier.stateCode ?? '',
    pan: supplier.pan ?? '',
    legalName: supplier.legalName ?? '',
  });
}

type SupplierGstRequest = Pick<AddSupplierRequest, 'registrationType' | 'gstin' | 'stateCode' | 'pan' | 'legalName'>;

export function supplierGstRequest(form: SupplierGstForm): SupplierGstRequest {
  const value = form.getRawValue();
  const overseas = value.registrationType === 'Overseas';
  return {
    registrationType: value.registrationType,
    gstin: supplierNeedsGstin(value.registrationType) ? value.gstin.trim().toUpperCase() || null : null,
    stateCode: overseas ? OVERSEAS_SUPPLIER_STATE : value.stateCode.trim() || null,
    pan: overseas ? null : value.pan.trim().toUpperCase() || null,
    legalName: value.legalName.trim() || null,
  };
}

function supplierGstError({ registrationType, gstin, stateCode, pan, legalName }: SupplierGstRequest): string | null {
  if (supplierNeedsGstin(registrationType)) {
    if (!gstin) return 'gstinRequired';
    if (!isValidGstin(gstin)) return 'gstinInvalid';
    if (stateCode && gstinStateCode(gstin) !== stateCode) return 'gstinStateMismatch';
  }
  if (registrationType === 'Unregistered' && !stateCode) return 'stateRequired';
  if (pan && !PAN.test(pan)) return 'panInvalid';
  if (pan && gstin && gstin.slice(2, 12) !== pan) return 'panGstinMismatch';
  if (legalName && legalName.length > 180) return 'legalNameTooLong';
  return null;
}
