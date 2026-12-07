import type { FormControl } from '@angular/forms';

import type { GstSupplyClass } from '../../../../shared/gst/gst-supply-class';
import type { HsnSuggestion } from '../../services/inventory.models';

/** Fills the fields from the only pair a lookup found, leaving alone a field the user has already edited. */
export function fillUntouchedFromHsnSuggestion(
  suggestion: HsnSuggestion,
  hsnCode: FormControl<string>,
  gstRate: FormControl<number>,
  supplyClass?: FormControl<GstSupplyClass>,
): void {
  if (!hsnCode.dirty) {
    hsnCode.setValue(suggestion.hsnCode);
  }
  // A non-taxable class the user chose keeps its rate at 0%, whatever rate the lookup found.
  const userChoseNonTaxable = supplyClass?.dirty === true && supplyClass.value !== 'Taxable';
  if (!gstRate.dirty && !userChoseNonTaxable) {
    if (suggestion.gstRate > 0 && supplyClass && !supplyClass.dirty && supplyClass.value !== 'Taxable') {
      supplyClass.setValue('Taxable');
    }
    gstRate.setValue(suggestion.gstRate);
    if (suggestion.gstRate === 0 && supplyClass && supplyClass.value === 'Taxable') {
      supplyClass.markAsTouched();
    }
  }
}

/** Fills both fields from the pair the user picked in the popup. */
export function fillFromPickedHsnSuggestion(
  suggestion: HsnSuggestion,
  hsnCode: FormControl<string>,
  gstRate: FormControl<number>,
  supplyClass?: FormControl<GstSupplyClass>,
): void {
  hsnCode.setValue(suggestion.hsnCode);
  if (suggestion.gstRate > 0 && supplyClass && supplyClass.value !== 'Taxable') {
    supplyClass.setValue('Taxable');
  }
  gstRate.setValue(suggestion.gstRate);
  if (suggestion.gstRate === 0 && supplyClass && supplyClass.value === 'Taxable') {
    supplyClass.markAsTouched();
  }
}
