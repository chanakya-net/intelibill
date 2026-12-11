import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  Output,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { LucideCheck } from '@lucide/angular';

import {
  fillFromPickedHsnSuggestion,
  fillUntouchedFromHsnSuggestion,
} from '../../inventory/components/hsn-suggestion-popup/hsn-suggestion-form';
import { HsnSuggestionPopupComponent } from '../../inventory/components/hsn-suggestion-popup/hsn-suggestion-popup.component';
import { HsnSuggestionLookupService } from '../../inventory/services/hsn-suggestion-lookup.service';
import type { HsnSuggestion } from '../../inventory/services/inventory.models';
import type { Service } from '../services/service.models';
import { ServiceService } from '../services/service.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import { GstClassificationFieldsComponent } from '../../../shared/gst/gst-classification-fields.component';
import { bindGstClassificationControls, gstClassificationValidator } from '../../../shared/gst/gst-classification-form';
import { normalizeSupplyClass } from '../../../shared/gst/gst-supply-class';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { hasProblemCode } from '../../../shared/utils/problem-code.util';

@Component({
  selector: 'app-edit-service-overlay',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucideCheck,
    GstClassificationFieldsComponent,
    HsnSuggestionPopupComponent,
    TranslocoPipe,
  ],
  providers: [HsnSuggestionLookupService],
  templateUrl: './edit-service-overlay.component.html',
  styleUrl: './edit-service-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EditServiceOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly serviceService = inject(ServiceService);
  readonly hsnLookup = inject(HsnSuggestionLookupService);
  readonly gstContext = inject(ShopGstCatalogueContextService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly isSubmitting = signal(false);
  readonly serverError = signal('');

  @Input({ required: true }) service!: Service;
  @Output() readonly closeRequested = new EventEmitter<void>();
  @Output() readonly saved = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group(
    {
      name: ['', InputValidators.requiredText(180)],
      description: ['', InputValidators.optionalText(1000)],
      price: [0, InputValidators.positiveNumber()],
      taxIncluded: [true],
      supplyClass: this.formBuilder.nonNullable.control<GstSupplyClass>('Taxable'),
      taxRatePercent: [0, InputValidators.percentage()],
      hsnCode: ['', InputValidators.hsnSacCode()],
    },
    {
      validators: gstClassificationValidator(this.gstContext.isRegularShop, 'taxRatePercent'),
    },
  );

  constructor() {
    bindGstClassificationControls({
      form: this.form,
      supplyClass: this.form.controls.supplyClass,
      taxRate: this.form.controls.taxRatePercent,
      hsnCode: this.form.controls.hsnCode,
      isRegularShop: this.gstContext.isRegularShop,
      noGst: this.gstContext.noGst,
      destroyRef: this.destroyRef,
    });
    this.form.events.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.cdr.markForCheck();
    });
  }

  ngOnInit(): void {
    this.serverError.set('');
    this.form.patchValue({
      name: this.service.name,
      description: this.service.description ?? '',
      price: this.service.price,
      taxIncluded: this.service.taxIncluded,
      supplyClass: normalizeSupplyClass(this.service.supplyClass),
      taxRatePercent: this.service.taxRatePercent,
      hsnCode: this.service.hsnCode ?? '',
    });
  }

  onClose(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onNameBlur(): void {
    void this.lookupHsn();
  }

  onHsnSuggestionPicked(suggestion: HsnSuggestion): void {
    if (!this.gstContext.salesHsnLookupContext()) return;
    fillFromPickedHsnSuggestion(
      suggestion,
      this.form.controls.hsnCode,
      this.form.controls.taxRatePercent,
      this.form.controls.supplyClass,
    );
  }

  async onSubmit(): Promise<void> {
    if (this.isSubmitting()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSubmitting.set(true);
    this.serverError.set('');

    this.serviceService
      .updateService(this.service.serviceId, {
        name: this.form.controls.name.value.trim(),
        description: this.nullableTrimmed(this.form.controls.description.value),
        price: Number(this.form.controls.price.value),
        ...(this.gstContext.noGst() ? {} : {
          hsnCode: this.nullableTrimmed(this.form.controls.hsnCode.value),
          supplyClass: this.form.controls.supplyClass.value,
          taxRatePercent: Number(this.form.controls.taxRatePercent.value),
          taxIncluded: this.form.controls.taxIncluded.value,
        }),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.saved.emit();
          this.closeRequested.emit();
          this.isSubmitting.set(false);
        },
        error: (error: unknown) => {
          this.serverError.set(
            hasProblemCode(error, 'Service.SupplyClassInvalid')
              ? 'errors.service.supplyClassInvalid'
              : hasProblemCode(error, 'Service.HsnCodeInvalid')
                ? 'services.validation.hsnSacPattern'
                : 'services.saveFailed',
          );
          this.isSubmitting.set(false);
        },
      });
  }

  private async lookupHsn(): Promise<void> {
    const profile = this.gstContext.salesHsnLookupContext();
    const name = this.form.controls.name.value;
    const only = await this.hsnLookup.lookup(name);
    if (only && profile === this.gstContext.salesHsnLookupContext() && name === this.form.controls.name.value) {
      fillUntouchedFromHsnSuggestion(
        only,
        this.form.controls.hsnCode,
        this.form.controls.taxRatePercent,
        this.form.controls.supplyClass,
      );
    }
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }
}
