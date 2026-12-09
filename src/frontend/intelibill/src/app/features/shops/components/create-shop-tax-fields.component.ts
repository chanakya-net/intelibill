import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { map, startWith, switchMap } from 'rxjs';

import { GST_STATE_OPTIONS } from '../../../shared/gst/gst-state-codes';
import type { DeclarableTaxRegime } from '../services/shop.service';
import type { ShopForm } from './create-shop-form';
import {
  E_INVOICE_STATUS_OPTIONS,
  TAX_REGIME_OPTIONS,
  isInvoiceSeriesExpanded,
  shouldShowGstinField,
  translatedOptions,
} from './manage-shop/shop-tax-profile-form.helper';

@Component({
  selector: 'app-create-shop-tax-fields',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './create-shop-tax-fields.component.html',
  styleUrl: './create-shop-tax-fields.component.scss',
})
export class CreateShopTaxFieldsComponent {
  readonly form = input.required<ShopForm>();
  readonly eInvoiceIndicator = input<boolean | null>(null);
  readonly regimeSelected = output<DeclarableTaxRegime>();

  readonly stateOptions = GST_STATE_OPTIONS;
  readonly regimeOptions = translatedOptions(inject(TranslocoService), TAX_REGIME_OPTIONS);
  readonly eInvoiceOptions = translatedOptions(inject(TranslocoService), E_INVOICE_STATUS_OPTIONS);

  private readonly formRevision = toSignal(
    toObservable(this.form).pipe(
      switchMap((form) => form.events.pipe(startWith(null))),
      map((_, index) => index),
    ),
    { initialValue: 0 },
  );

  readonly selectedRegime = computed(() => {
    this.formRevision();
    return this.form().controls.taxRegime.value;
  });

  readonly isRegularRegime = computed(() => this.selectedRegime() === 'Regular');
  readonly isUnregisteredRegime = computed(() => this.selectedRegime() === 'Unregistered');

  readonly showGstinField = computed(() => {
    this.formRevision();
    return shouldShowGstinField(this.form());
  });

  readonly isSeriesExpanded = computed(() => {
    this.formRevision();
    const { invoiceSeriesCode, creditNoteSeriesCode } = this.form().controls;
    return isInvoiceSeriesExpanded(invoiceSeriesCode, creditNoteSeriesCode);
  });

  readonly regimeRequiredError = computed(() => {
    this.formRevision();
    const control = this.form().controls.taxRegime;
    return control.touched && control.hasError('required');
  });

  readonly stateRequiredError = computed(() => {
    this.formRevision();
    const control = this.form().controls.stateCode;
    return control.touched && control.hasError('required');
  });

  readonly legalNameMaxLengthError = computed(() => {
    this.formRevision();
    const control = this.form().controls.legalName;
    return control.touched && control.hasError('maxlength');
  });

  readonly gstinInvalid = computed(() => {
    this.formRevision();
    const control = this.form().controls.gstNumber;
    return control.touched && control.invalid;
  });

  readonly gstinFormatError = computed(() => {
    this.formRevision();
    const control = this.form().controls.gstNumber;
    return control.touched && (control.hasError('pattern') || control.hasError('gstinChecksum'));
  });

  readonly gstinRequiredError = computed(() => {
    this.formRevision();
    return this.form().controls.gstNumber.touched && this.form().hasError('gstinRequired');
  });

  readonly gstinStateMismatchError = computed(() => {
    this.formRevision();
    return this.form().controls.gstNumber.touched && this.form().hasError('gstinStateMismatch');
  });

  readonly gstinNotAllowedError = computed(() => {
    this.formRevision();
    return this.form().controls.gstNumber.touched && this.form().hasError('gstinNotAllowed');
  });

  readonly eInvoiceRequiredError = computed(() => {
    this.formRevision();
    return this.form().controls.eInvoiceStatus.touched && this.form().hasError('eInvoiceStatusRequired');
  });

  readonly showEInvoiceWarning = computed(() => {
    this.formRevision();
    return this.isRegularRegime() && this.form().controls.eInvoiceStatus.value === 'Required';
  });

  readonly seriesCodeError = computed(() => {
    this.formRevision();
    const control = this.form().controls.invoiceSeriesCode;
    return control.touched && control.invalid;
  });

  readonly creditNoteSeriesCodeError = computed(() => {
    this.formRevision();
    const control = this.form().controls.creditNoteSeriesCode;
    return control.touched && control.invalid;
  });

  readonly seriesCodesDifferError = computed(() => {
    this.formRevision();
    const { invoiceSeriesCode, creditNoteSeriesCode } = this.form().controls;
    return this.form().hasError('seriesCodesMustDiffer')
      && (invoiceSeriesCode.touched || creditNoteSeriesCode.touched);
  });

  readonly eInvoiceDescribedBy = computed(() =>
    this.eInvoiceIndicator() !== null ? 'create-shop-einvoice-source' : null,
  );

  readonly eInvoiceSourceKey = computed(() =>
    this.eInvoiceIndicator() ? 'shops.createGst.eInvoiceEnabled' : 'shops.createGst.eInvoiceDisabled',
  );
}
