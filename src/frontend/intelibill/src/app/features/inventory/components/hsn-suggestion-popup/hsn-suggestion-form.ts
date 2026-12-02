import type { FormControl } from '@angular/forms';

import type { HsnSuggestion } from '../../services/inventory.models';

/** Fills the fields from the only pair a lookup found, leaving alone a field the user has already edited. */
export function fillUntouchedFromHsnSuggestion(
  suggestion: HsnSuggestion,
  hsnCode: FormControl<string>,
  gstRate: FormControl<number>,
): void {
  if (!hsnCode.dirty) {
    hsnCode.setValue(suggestion.hsnCode);
  }
  if (!gstRate.dirty) {
    gstRate.setValue(suggestion.gstRate);
  }
}

/** Fills both fields from the pair the user picked in the popup. */
export function fillFromPickedHsnSuggestion(
  suggestion: HsnSuggestion,
  hsnCode: FormControl<string>,
  gstRate: FormControl<number>,
): void {
  hsnCode.setValue(suggestion.hsnCode);
  gstRate.setValue(suggestion.gstRate);
}
