import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { map, startWith, switchMap } from 'rxjs';
import { gstinStateCode, isValidGstin } from '../../../shared/forms/input-validation';
import { GST_STATE_OPTIONS } from '../../../shared/gst/gst-state-codes';
import {
  type SupplierGstForm,
  OVERSEAS_SUPPLIER_STATE,
  SUPPLIER_REGISTRATION_TYPES,
  supplierNeedsGstin,
} from './supplier-gst-form';

@Component({
  selector: 'app-supplier-gst-fields',
  standalone: true,
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './supplier-gst-fields.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierGstFieldsComponent {
  readonly form = input.required<SupplierGstForm>();
  readonly registrationTypes = SUPPLIER_REGISTRATION_TYPES;
  readonly states = GST_STATE_OPTIONS;

  private readonly formSnapshot = toSignal(toObservable(this.form).pipe(
    switchMap(form => form.events.pipe(startWith(null), map(() => ({
      type: form.controls.registrationType.value,
      error: form.touched ? form.errors?.['supplierGst'] : null,
    })))),
  ));

  readonly needsGstin = computed(() => supplierNeedsGstin(this.formSnapshot()?.type ?? 'Unregistered'));
  readonly overseas = computed(() => this.formSnapshot()?.type === 'Overseas');
  readonly errorKey = computed(() => {
    const error = this.formSnapshot()?.error;
    return typeof error === 'string' ? `errors.suppliers.${error}` : null;
  });

  onRegistrationChange(): void {
    const { registrationType, gstin, stateCode, pan } = this.form().controls;
    if (!supplierNeedsGstin(registrationType.value)) gstin.setValue('');
    if (registrationType.value === 'Overseas') {
      stateCode.setValue(OVERSEAS_SUPPLIER_STATE);
      pan.setValue('');
    } else if (stateCode.value === OVERSEAS_SUPPLIER_STATE) {
      stateCode.setValue('');
    }
  }

  onGstinInput(event: Event): void {
    const input = event.target;
    if (!(input instanceof HTMLInputElement) || !isValidGstin(input.value)) return;

    const state = this.form().controls.stateCode;
    // An explicit selection remains visible so the merchant can resolve a mismatch.
    if (!state.dirty) state.setValue(gstinStateCode(input.value) ?? '');
  }
}
