import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  Output,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Store } from '@ngrx/store';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbAutocompleteComponent, IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { LucidePlus } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';

import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { type BarcodeFilterEvent, InventoryBarcodeFieldComponent } from './barcode-field.component';
import { fillFromPickedHsnSuggestion, fillUntouchedFromHsnSuggestion } from './hsn-suggestion-popup/hsn-suggestion-form';
import { HsnSuggestionPopupComponent } from './hsn-suggestion-popup/hsn-suggestion-popup.component';
import { BarcodeScannerDialogComponent } from '../../../shared/components/barcode-scanner-dialog.component';
import type { RootState } from '../../../core/state/app.state';
import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import { InventoryActions } from '../state/inventory.actions';
import { HsnSuggestionLookupService } from '../services/hsn-suggestion-lookup.service';
import type { HsnSuggestion } from '../services/inventory.models';
import { InventoryService } from '../services/inventory.service';
import type { BarcodeDetection } from '../../../core/services/barcode-detector.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import { GstClassificationFieldsComponent } from '../../../shared/gst/gst-classification-fields.component';
import { bindGstClassificationControls, gstClassificationValidator } from '../../../shared/gst/gst-classification-form';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { ITEM_QUANTITY_SCALE_OPTIONS, bindQuantityScaleToUnit, quantityScaleToSend } from './item-unit-scale';
import { selectInventoryErrorMessage, selectInventorySubmitting } from '../state/inventory.selectors';

@Component({
  selector: 'app-add-product-overlay',
  standalone: true,
  imports: [
    DefinitionAccessNoticeComponent,
    ReactiveFormsModule,
    IbAutocompleteComponent,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucidePlus,
    InventoryBarcodeFieldComponent,
    BarcodeScannerDialogComponent,
    GstClassificationFieldsComponent,
    HsnSuggestionPopupComponent,
    TranslocoPipe,
  ],
  providers: [HsnSuggestionLookupService],
  templateUrl: './add-product-overlay.component.html',
  styleUrls: ['./product-form-dialog.scss', './add-product-overlay.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AddProductOverlayComponent implements OnInit {
  readonly definitionAccess = inject(OperatingAccessHintService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly catalogSync = inject(ProductCatalogSyncService);
  private readonly inventoryService = inject(InventoryService);
  readonly hsnLookup = inject(HsnSuggestionLookupService);
  readonly gstContext = inject(ShopGstCatalogueContextService);
  readonly hsnFocused = signal(false);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly scaleOptions = ITEM_QUANTITY_SCALE_OPTIONS;

  readonly isSubmitting = this.store.selectSignal(selectInventorySubmitting);
  readonly serverError = this.store.selectSignal(selectInventoryErrorMessage);
  readonly nameSuggestions = signal<string[]>([]);
  readonly barcodeSuggestions = signal<string[]>([]);
  readonly barcodeGenerating = signal(false);
  readonly barcodeGenerateError = signal('');
  readonly barcodeReplaceConfirmVisible = signal(false);
  readonly isScannerOpen = signal(false);
  private pendingGeneratedBarcode: string | null = null;

  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group(
    {
      name: ['', InputValidators.requiredText(180)],
      barcode: ['', InputValidators.requiredText(128)],
      description: ['', InputValidators.optionalText(1000)],
      uom: ['', InputValidators.requiredText(32)],
      quantityScale: [0],
      supplyClass: this.formBuilder.nonNullable.control<GstSupplyClass>('Taxable'),
      hsnCode: ['', InputValidators.hsnSacCode()],
      defaultTaxRatePercent: [0, InputValidators.percentage()],
      isActive: [true],
    },
    {
      validators: gstClassificationValidator(
        this.gstContext.isRegularShop,
        'defaultTaxRatePercent',
      ),
    },
  );

  constructor() {
    bindGstClassificationControls({
      form: this.form,
      supplyClass: this.form.controls.supplyClass,
      taxRate: this.form.controls.defaultTaxRatePercent,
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
    bindQuantityScaleToUnit(
      this.form.controls.uom,
      this.form.controls.quantityScale,
      this.destroyRef,
    );
    this.store.dispatch(InventoryActions.clearError());
    this.store.dispatch(InventoryActions.clearMutationStatus());
  }

  onNameInput(event: Event): void {
    const query = (event.target as HTMLInputElement | null)?.value ?? '';
    this.onFilterName({ query });
  }

  onNameFocus(): void {
    this.onFilterName({ query: this.form.controls.name.value });
  }

  onNameFieldBlur(): void {
    this.onNameBlur();
  }

  onNameSuggestionPick(name: string): void {
    this.form.controls.name.setValue(name);
    this.onNameSelected(name);
  }

  onFilterName(event: BarcodeFilterEvent): void {
    this.nameSuggestions.set(this.catalogSync.filterByName(event.query).map((e) => e.name));
  }

  onFilterBarcode(event: BarcodeFilterEvent): void {
    this.barcodeSuggestions.set(
      this.catalogSync.filterByBarcode(event.query).map((e) => e.barcode),
    );
  }

  onNameSelected(name: string): void {
    const entry = this.catalogSync.findByName(name);
    if (entry) {
      this.form.controls.barcode.setValue(entry.barcode);
    }
    void this.lookupHsnAndTax();
  }

  onBarcodeSelected(barcode: string): void {
    const entry = this.catalogSync.findByBarcode(barcode);
    if (entry) {
      this.form.controls.name.setValue(entry.name);
      void this.lookupHsnAndTax();
    }
  }

  onNameBlur(): void {
    void this.lookupHsnAndTax();
  }

  onHsnSuggestionPicked(suggestion: HsnSuggestion): void {
    if (!this.gstContext.salesHsnLookupContext()) return;
    fillFromPickedHsnSuggestion(
      suggestion,
      this.form.controls.hsnCode,
      this.form.controls.defaultTaxRatePercent,
      this.form.controls.supplyClass,
    );
  }

  async onGenerateBarcode(): Promise<void> {
    if (this.barcodeGenerating()) {
      return;
    }

    const currentBarcode = this.form.controls.barcode.value.trim();
    const scope = this.definitionAccess.scope();
    this.barcodeGenerating.set(true);
    this.barcodeGenerateError.set('');
    try {
      const result = await firstValueFrom(this.inventoryService.generateItemBarcode());
      if (scope !== this.definitionAccess.scope()) {
        return;
      }
      if (currentBarcode) {
        this.pendingGeneratedBarcode = result.barcode;
        this.barcodeReplaceConfirmVisible.set(true);
      } else {
        this.form.controls.barcode.setValue(result.barcode);
      }
    } catch (error) {
      this.barcodeGenerateError.set(
        this.definitionAccess.creationError(error, scope, 'inventory.generateBarcodeError') ?? '',
      );
    } finally {
      this.barcodeGenerating.set(false);
    }
  }

  confirmBarcodeReplace(): void {
    if (this.pendingGeneratedBarcode) {
      this.form.controls.barcode.setValue(this.pendingGeneratedBarcode);
    }
    this.pendingGeneratedBarcode = null;
    this.barcodeReplaceConfirmVisible.set(false);
  }

  cancelBarcodeReplace(): void {
    this.pendingGeneratedBarcode = null;
    this.barcodeReplaceConfirmVisible.set(false);
  }

  openScanner(): void {
    this.isScannerOpen.set(true);
  }

  onScannerVisibilityChange(visible: boolean): void {
    this.isScannerOpen.set(visible);
  }

  onBarcodeDetected(detection: BarcodeDetection): void {
    const barcode = detection.value.trim();
    if (!barcode) {
      return;
    }
    this.form.controls.barcode.setValue(barcode);
    this.form.controls.barcode.markAsTouched();
    this.isScannerOpen.set(false);
  }

  onClose(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onSubmit(): void {
    if (this.isSubmitting() || this.definitionAccess.blockingMessage()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.store.dispatch(InventoryActions.clearError());
    this.store.dispatch(InventoryActions.clearMutationStatus());
    this.store.dispatch(
      InventoryActions.addItemRequested({
        payload: {
          name: this.form.controls.name.value.trim(),
          barcode: this.form.controls.barcode.value.trim(),
          description: this.nullableTrimmed(this.form.controls.description.value),
          uom: this.form.controls.uom.value.trim(),
          quantityScale: quantityScaleToSend(
            this.form.controls.uom.value,
            this.form.controls.quantityScale.value,
          ),
          hsnCode: this.gstContext.noGst() ? null : this.nullableTrimmed(this.form.controls.hsnCode.value),
          supplyClass: this.gstContext.noGst() ? 'Taxable' : this.form.controls.supplyClass.value,
          defaultTaxRatePercent: this.gstContext.noGst() ? 0 : Number(this.form.controls.defaultTaxRatePercent.value),
          isActive: this.form.controls.isActive.value,
        },
      }),
    );
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }

  private async lookupHsnAndTax(): Promise<void> {
    const profile = this.gstContext.salesHsnLookupContext();
    const name = this.form.controls.name.value;
    const only = await this.hsnLookup.lookup(name);
    if (only && profile === this.gstContext.salesHsnLookupContext() && name === this.form.controls.name.value) {
      fillUntouchedFromHsnSuggestion(
        only,
        this.form.controls.hsnCode,
        this.form.controls.defaultTaxRatePercent,
        this.form.controls.supplyClass,
      );
    }
  }
}
