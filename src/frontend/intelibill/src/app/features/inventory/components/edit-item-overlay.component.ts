import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import { DecimalPipe } from '@angular/common';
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
import { Store } from '@ngrx/store';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbDialogComponent,
  IbErrorBannerComponent,
  IbTagComponent,
} from '@intelibill/ui';
import { LucideCheck } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';

import { ExpiryPolicyFormComponent } from '../../expiry/components/expiry-policy-form.component';
import { ExpiryPolicyService } from '../../expiry/services/expiry-policy.service';
import { type BarcodeFilterEvent, InventoryBarcodeFieldComponent } from './barcode-field.component';
import { BarcodeScannerDialogComponent } from '../../../shared/components/barcode-scanner-dialog.component';
import type { RootState } from '../../../core/state/app.state';
import { InventoryActions } from '../state/inventory.actions';
import { selectInventoryErrorMessage, selectInventorySubmitting } from '../state/inventory.selectors';
import { InventoryService } from '../services/inventory.service';
import type { Item } from '../services/inventory.models';
import type { BarcodeDetection } from '../../../core/services/barcode-detector.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import { GstClassificationFieldsComponent } from '../../../shared/gst/gst-classification-fields.component';
import { bindGstClassificationControls, gstClassificationValidator } from '../../../shared/gst/gst-classification-form';
import { normalizeSupplyClass } from '../../../shared/gst/gst-supply-class';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import {
  ITEM_QUANTITY_SCALE_OPTIONS,
  bindQuantityScaleToUnit,
  quantityScaleToSend,
} from './item-unit-scale';

@Component({
  selector: 'app-edit-item-overlay',
  standalone: true,
  imports: [
    DecimalPipe,
    ExpiryPolicyFormComponent,
    ReactiveFormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    IbTagComponent,
    LucideCheck,
    InventoryBarcodeFieldComponent,
    BarcodeScannerDialogComponent,
    GstClassificationFieldsComponent,
    TranslocoPipe,
  ],
  templateUrl: './edit-item-overlay.component.html',
  styleUrls: ['./product-form-dialog.scss', './edit-item-overlay.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EditItemOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly inventoryService = inject(InventoryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);
  readonly expiryPolicies = inject(ExpiryPolicyService);
  readonly gstContext = inject(ShopGstCatalogueContextService);
  readonly scaleOptions = ITEM_QUANTITY_SCALE_OPTIONS;

  @Input({ required: true }) item!: Item;

  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly isSubmitting = this.store.selectSignal(selectInventorySubmitting);
  readonly serverError = this.store.selectSignal(selectInventoryErrorMessage);
  readonly barcodeGenerating = signal(false);
  readonly barcodeGenerateError = signal('');
  readonly barcodeReplaceConfirmVisible = signal(false);
  readonly isScannerOpen = signal(false);
  readonly barcodeSuggestions: string[] = [];
  private pendingGeneratedBarcode: string | null = null;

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
    this.store.dispatch(InventoryActions.clearError());
    this.store.dispatch(InventoryActions.clearMutationStatus());

    this.form.controls.name.setValue(this.item.name);
    this.form.controls.barcode.setValue(this.item.barcode);
    this.form.controls.description.setValue(this.item.description ?? '');
    this.form.controls.uom.setValue(this.item.uom);
    this.form.controls.quantityScale.setValue(this.item.quantityScale);
    bindQuantityScaleToUnit(
      this.form.controls.uom,
      this.form.controls.quantityScale,
      this.destroyRef,
    );
    this.form.controls.hsnCode.setValue(this.item.hsnCode ?? '');
    this.form.controls.defaultTaxRatePercent.setValue(this.item.defaultTaxRatePercent);
    this.form.controls.supplyClass.setValue(normalizeSupplyClass(this.item.supplyClass));
  }

  // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Keep the shared callback signature for existing callers.
  onFilterBarcode(_event: BarcodeFilterEvent): void {
    // Edit form uses free-text barcode entry without catalog suggestions.
  }

  async onGenerateBarcode(): Promise<void> {
    if (this.barcodeGenerating()) {
      return;
    }

    this.barcodeGenerating.set(true);
    this.barcodeGenerateError.set('');
    try {
      const result = await firstValueFrom(this.inventoryService.generateItemBarcode());
      this.pendingGeneratedBarcode = result.barcode;
      this.barcodeReplaceConfirmVisible.set(true);
    } catch {
      this.barcodeGenerateError.set('inventory.generateBarcodeError');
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
    if (this.isSubmitting()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.store.dispatch(InventoryActions.clearError());
    this.store.dispatch(InventoryActions.clearMutationStatus());
    this.store.dispatch(
      InventoryActions.updateItemRequested({
        itemId: this.item.id,
        payload: {
          name: this.form.controls.name.value.trim(),
          barcode: this.form.controls.barcode.value.trim(),
          description: this.nullableTrimmed(this.form.controls.description.value),
          uom: this.form.controls.uom.value.trim(),
          ...this.scalePayload(),
          ...(this.gstContext.noGst() ? {} : {
            hsnCode: this.nullableTrimmed(this.form.controls.hsnCode.value),
            supplyClass: this.form.controls.supplyClass.value,
            defaultTaxRatePercent: Number(this.form.controls.defaultTaxRatePercent.value),
          }),
        },
      }),
    );
  }

  private scalePayload(): { quantityScale?: number } {
    const scale = quantityScaleToSend(
      this.form.controls.uom.value,
      this.form.controls.quantityScale.value,
    );
    return scale === null ? {} : { quantityScale: scale };
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }

  getStockSeverity(): 'danger' | 'warn' | 'success' {
    const stock = this.item.currentStock;
    if (stock <= 5) {
      return 'danger';
    }
    if (stock < 50) {
      return 'warn';
    }
    return 'success';
  }
}
