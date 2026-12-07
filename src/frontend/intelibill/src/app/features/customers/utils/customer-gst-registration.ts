import type { ValidatorFn } from '@angular/forms';
import { gstinStateCode, isValidGstin } from '../../../shared/forms/input-validation';
import { isKnownGstStateCode } from '../../../shared/gst/gst-state-codes';
import type { CustomerRegistrationType } from '../services/customer.service';

export const CUSTOMER_GST_REGISTRATION_TYPES: readonly CustomerRegistrationType[] = [
  'Regular', 'Composition', 'Uin', 'Sez',
];

export const customerGstIdentifier: ValidatorFn = form => {
  const id = String(form.get('gstin')?.value ?? '').trim().toUpperCase();
  if (!id) return null;
  const type = form.get('registrationType')?.value;
  if (type === 'Unregistered') return { gstinNotAllowed: true };
  if (type === 'Uin') {
    const valid = /^[0-9]{2}[A-Z0-9]{13}$/.test(id) && isKnownGstStateCode(gstinStateCode(id));
    return valid ? null : { uinInvalid: true };
  }
  return isValidGstin(id) ? null : { gstinInvalid: true };
};
