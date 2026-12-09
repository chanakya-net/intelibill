import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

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

  isRegularRegime(): boolean {
    return this.form().controls.taxRegime.value === 'Regular';
  }

  isUnregisteredRegime(): boolean {
    return this.form().controls.taxRegime.value === 'Unregistered';
  }

  showGstinField(): boolean {
    return shouldShowGstinField(this.form());
  }

  isSeriesExpanded(): boolean {
    const { invoiceSeriesCode, creditNoteSeriesCode } = this.form().controls;
    return isInvoiceSeriesExpanded(invoiceSeriesCode, creditNoteSeriesCode);
  }
}
