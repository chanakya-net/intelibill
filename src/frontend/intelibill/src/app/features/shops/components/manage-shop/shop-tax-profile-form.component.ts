import { DatePipe } from '@angular/common';
import {
  type OnChanges,
  type OnInit,
  type SimpleChanges,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  EventEmitter,
  Input,
  Output,
  inject,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { InputValidators } from '../../../../shared/forms/input-validation';
import { GST_STATE_OPTIONS } from '../../../../shared/gst/gst-state-codes';
import type {
  DeclarableTaxRegime,
  ShopDetailsDto,
  UpdateShopTaxProfileRequest,
} from '../../services/shop.service';
import { isAnotherShop } from './manage-shop-form.helper';
import {
  E_INVOICE_STATUS_OPTIONS,
  TAX_REGIME_OPTIONS,
  applyTaxRegimeChoice,
  createTaxProfileControls,
  isInvoiceSeriesExpanded,
  shouldShowGstinField,
  taxProfileFormValue,
  taxRegistrationValidator,
  toCreateShopTaxProfileRequest,
  toOptionalGstin,
  translatedOptions,
} from './shop-tax-profile-form.helper';

/**
 * The shop's GST registration, saved on its own (PUT shops/{id}/tax-profile). Only the owner may change it; everyone
 * else sees it read-only, together with the warning that billing is blocked until it is declared.
 */
@Component({
  selector: 'app-shop-tax-profile-form',
  standalone: true,
  imports: [DatePipe, ReactiveFormsModule, IbButtonDirective, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-tax-profile-form.component.html',
  styleUrl: './shop-tax-profile-form.component.scss',
})
export class ShopTaxProfileFormComponent implements OnInit, OnChanges {
  private readonly formBuilder = inject(FormBuilder);
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() details: ShopDetailsDto | null = null;
  @Input() canEdit = false;
  @Input() disabled = false;
  @Input() submitting = false;
  @Input() errorMessage = '';
  @Input() saved = false;
  @Input() showHeader = true;
  @Output() readonly saveRequested = new EventEmitter<UpdateShopTaxProfileRequest>();

  readonly stateOptions = [...GST_STATE_OPTIONS];
  readonly regimeOptions = translatedOptions(inject(TranslocoService), TAX_REGIME_OPTIONS);
  readonly eInvoiceOptions = translatedOptions(inject(TranslocoService), E_INVOICE_STATUS_OPTIONS);

  readonly form = this.formBuilder.nonNullable.group(
    {
      ...createTaxProfileControls(),
      gstNumber: ['', InputValidators.gstin()],
      gstRegistrationDate: [''],
    },
    { validators: taxRegistrationValidator() },
  );

  constructor() {
    this.form.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
  }

  ngOnInit(): void {
    this.syncEditability();
  }

  ngOnChanges(changes: SimpleChanges): void {
    // Refreshed details (after a shop details save) keep a profile the owner is still editing.
    if (changes['details'] && (this.form.pristine || isAnotherShop(changes['details']))) {
      this.patchFromDetails();
    }
    this.syncEditability();
  }

  isNotDeclared(): boolean {
    return this.details?.taxProfile?.taxRegime === 'NotDeclared';
  }

  isRegular(): boolean {
    return this.form.controls.taxRegime.value === 'Regular';
  }

  isUnregistered(): boolean {
    return this.form.controls.taxRegime.value === 'Unregistered';
  }

  showGstinField(): boolean {
    return shouldShowGstinField(this.form);
  }

  isSeriesExpanded(): boolean {
    return isInvoiceSeriesExpanded(
      this.form.controls.invoiceSeriesCode,
      this.form.controls.creditNoteSeriesCode,
    );
  }

  selectRegime(regime: DeclarableTaxRegime): void {
    if (!this.form.disabled) {
      applyTaxRegimeChoice(this.form, regime);
    }
  }

  eInvoiceRequired(): boolean {
    return this.isRegular() && this.form.controls.eInvoiceStatus.value === 'Required';
  }

  onSave(): void {
    if (!this.canEdit || this.disabled || this.submitting) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const registrationDate = value.gstRegistrationDate.trim();
    this.saveRequested.emit({
      ...toCreateShopTaxProfileRequest(value),
      gstNumber: value.taxRegime === 'Unregistered' ? null : toOptionalGstin(value.gstNumber),
      ...(value.taxRegime !== 'Unregistered' && registrationDate
        ? { gstRegistrationDate: registrationDate }
        : {}),
    });
  }

  private syncEditability(): void {
    const editable = this.canEdit && !this.disabled;
    if (editable && this.form.disabled) {
      this.form.enable({ emitEvent: false });
    }
    if (!editable && this.form.enabled) {
      this.form.disable({ emitEvent: false });
    }
  }

  private patchFromDetails(): void {
    this.form.reset(
      {
        ...taxProfileFormValue(this.details?.taxProfile),
        gstNumber: this.details?.gstNumber ?? '',
        gstRegistrationDate:
          this.details?.taxProfile?.gstRegistrationDate ??
          this.details?.gstRegistrationDate ??
          '',
      },
      { emitEvent: false },
    );
  }
}
