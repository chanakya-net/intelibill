import { type DestroyRef, effect, type Signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { AbstractControl, FormControl, FormGroup, ValidationErrors, ValidatorFn } from '@angular/forms';

import { type GstSupplyClass, normalizeHsnCode } from './gst-supply-class';

export interface GstClassificationBindingOptions {
  readonly form: FormGroup;
  readonly supplyClass: FormControl<GstSupplyClass>;
  readonly taxRate: FormControl<number>;
  readonly hsnCode: FormControl<string>;
  readonly isRegularShop: Signal<boolean>;
  readonly noGst?: Signal<boolean>;
  readonly destroyRef: DestroyRef;
}

/** Cross-field GST validation for Regular-shop items and services. */
export function gstClassificationValidator(
  isRegularShop: Signal<boolean>,
  taxRateControlName: string,
): ValidatorFn {
  return (group: AbstractControl): ValidationErrors | null => {
    if (skipClassificationValidation(isRegularShop, group)) {
      return null;
    }

    const supplyClass = (group.get('supplyClass')?.value as GstSupplyClass | null) ?? 'Taxable';
    const taxRate = Number(group.get(taxRateControlName)?.value ?? 0);
    const hsnCode = normalizeHsnCode(group.get('hsnCode')?.value as string | null);
    const errors: ValidationErrors = {};

    if (supplyClass === 'Taxable' && taxRate === 0) {
      errors['supplyClassRequired'] = true;
    }

    if (supplyClass !== 'Taxable' && taxRate > 0) {
      errors['supplyClassRequiresZeroRate'] = true;
    }

    if (supplyClass !== 'NonGst' && hsnCode === null) {
      errors['hsnRequiredForRegular'] = true;
    }

    return Object.keys(errors).length > 0 ? errors : null;
  };
}

function skipClassificationValidation(isRegularShop: Signal<boolean>, group: AbstractControl) {
  return !isRegularShop() || group.get('hsnCode')?.disabled;
}

/**
 * Keeps the tax rate locked to 0 for non-taxable supply classes and re-runs form validation when the active shop's
 * GST regime changes.
 */
export function bindGstClassificationControls(options: GstClassificationBindingOptions): void {
  const { form, supplyClass, taxRate, hsnCode, isRegularShop, noGst, destroyRef } = options;

  const syncTaxRateControl = (cls: GstSupplyClass): void => {
    if (noGst?.()) {
      taxRate.disable({ emitEvent: false });
    } else if (cls !== 'Taxable') {
      if (Number(taxRate.value) !== 0) {
        taxRate.setValue(0, { emitEvent: false });
      }
      if (taxRate.enabled) {
        taxRate.disable({ emitEvent: false });
      }
    } else if (taxRate.disabled) {
      taxRate.enable({ emitEvent: false });
    }
    form.updateValueAndValidity({ emitEvent: false });
  };

  syncTaxRateControl(supplyClass.value);
  supplyClass.valueChanges.pipe(takeUntilDestroyed(destroyRef)).subscribe(syncTaxRateControl);

  effect(() => {
    isRegularShop();
    if (noGst?.()) {
      hsnCode.disable({ emitEvent: false });
    } else {
      hsnCode.enable({ emitEvent: false });
    }
    syncTaxRateControl(supplyClass.value);
  });
}
