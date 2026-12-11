import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  input,
  output,
  viewChild,
} from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { type AbstractControl, type FormGroup, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { map, startWith, switchMap } from 'rxjs';

import type { GstSupplyClass } from './gst-supply-class';

interface SupplyClassOption {
  readonly value: GstSupplyClass;
  readonly labelKey: string;
}

const SUPPLY_CLASS_OPTIONS: readonly SupplyClassOption[] = [
  { value: 'Taxable', labelKey: 'gst.supplyClass.taxable' },
  { value: 'NilRated', labelKey: 'gst.supplyClass.nilRated' },
  { value: 'Exempt', labelKey: 'gst.supplyClass.exempt' },
  { value: 'NonGst', labelKey: 'gst.supplyClass.nonGst' },
];

@Component({
  selector: 'app-gst-classification-fields',
  standalone: true,
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './gst-classification-fields.component.html',
  host: { style: 'display: contents' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GstClassificationFieldsComponent {
  readonly formGroup = input.required<FormGroup>();
  readonly idPrefix = input.required<string>();
  readonly taxRateControlName = input<string>('defaultTaxRatePercent');
  readonly hsnLabelKey = input<string>('hsn.hsnCode');
  readonly taxRateLabelKey = input<string>('inventory.taxRatePercent');
  readonly hsnPatternErrorKey = input<string>('errors.item.hsnCodeInvalid');
  readonly taxRateRangeErrorKey = input<string>('services.validation.taxRateRange');
  readonly isRegularShop = input<boolean>(false);
  readonly minHsnDigits = input<number>(4);
  readonly hsnAriaExpanded = input<boolean | null>(null);
  readonly hsnAriaControls = input<string | null>(null);
  readonly hsnAriaActiveDescendant = input<string | null>(null);
  readonly hsnComboboxRole = input<boolean>(false);

  readonly hsnFocusChange = output<boolean>();
  readonly hsnKeydown = output<KeyboardEvent>();

  readonly hsnInputEl = viewChild<ElementRef<HTMLInputElement>>('hsnInput');
  readonly supplyClassOptions = SUPPLY_CLASS_OPTIONS;

  /** Not gated on touch: only a programmatic fill or stored data can leave a rate on a class that carries none. */
  readonly showSupplyClassRateError = toSignal(
    toObservable(this.formGroup).pipe(
      switchMap((form) =>
        form.events.pipe(
          startWith(null),
          map(() => form.hasError('supplyClassRequiresZeroRate')),
        ),
      ),
    ),
    { initialValue: false },
  );

  supplyClassControl(): AbstractControl | null {
    return this.formGroup().get('supplyClass');
  }

  hsnControl(): AbstractControl | null {
    return this.formGroup().get('hsnCode');
  }

  taxRateControl(): AbstractControl | null {
    return this.formGroup().get(this.taxRateControlName());
  }

  supplyClassValue(): GstSupplyClass {
    return (this.supplyClassControl()?.value as GstSupplyClass | null) ?? 'Taxable';
  }

  showSupplyClassRequiredError(): boolean {
    const supplyClass = this.supplyClassControl();
    const taxRate = this.taxRateControl();
    return (
      this.formGroup().hasError('supplyClassRequired') &&
      Boolean(supplyClass?.touched || taxRate?.touched)
    );
  }

  showHsnRequiredError(): boolean {
    const hsn = this.hsnControl();
    return (
      this.formGroup().hasError('hsnRequiredForRegular') &&
      !hsn?.invalid &&
      Boolean(hsn?.touched)
    );
  }

  hsnHasError(): boolean {
    const hsn = this.hsnControl();
    return Boolean((hsn?.invalid && hsn.touched) || this.showHsnRequiredError());
  }

  showHsnMinDigitsHint(): boolean {
    return this.isRegularShop() && this.supplyClassValue() !== 'NonGst';
  }
}
