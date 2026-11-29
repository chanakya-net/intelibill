import {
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
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbButtonDirective } from '@intelibill/ui';
import { LucideMinus, LucidePlus } from '@lucide/angular';
import { BrnCollapsible, BrnCollapsibleContent, BrnCollapsibleTrigger } from '@spartan-ng/brain/collapsible';

import { InventoryInboundDraftRow } from '../../../../core/storage/inventory-draft-indexeddb.service';
import { BarcodeFilterEvent, InventoryBarcodeFieldComponent } from '../barcode-field.component';
import { BatchHsnPickerDialogComponent } from './batch-hsn-picker-dialog.component';
import { BatchRowFormStateService } from '../../services/batch-row-form-state.service';

@Component({
  selector: 'app-batch-row-form',
  standalone: true,
  imports: [
    BrnCollapsible,
    BrnCollapsibleContent,
    BrnCollapsibleTrigger,
    FormsModule,
    ReactiveFormsModule,
    IbButtonDirective,
    LucideMinus,
    LucidePlus,
    TranslocoPipe,
    InventoryBarcodeFieldComponent,
    BatchHsnPickerDialogComponent,
  ],
  templateUrl: './batch-row-form.component.html',
  styleUrl: './batch-row-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BatchRowFormComponent {
  readonly state = inject(BatchRowFormStateService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly form = this.state.form;
  readonly optionalDetailsExpanded = signal(false);
  readonly pricingGuardVisible = signal(false);
  readonly barcodeReplaceConfirmVisible = signal(false);
  readonly nameSuggestionsOpen = signal(false);
  readonly supplierSuggestionsOpen = signal(false);
  private pendingGeneratedBarcode: string | null = null;

  @Input() canSubmit: () => boolean = () => true;

  @Output() readonly rowSubmitted = new EventEmitter<InventoryInboundDraftRow>();
  @Output() readonly rowAdded = new EventEmitter<InventoryInboundDraftRow>();
  @Output() readonly scannerRequested = new EventEmitter<void>();
  @Output() readonly scanRequested = new EventEmitter<void>();

  constructor() {
    this.form.events.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.cdr.markForCheck();
    });
  }

  onOptionalDetailsExpandedChange(expanded: boolean): void {
    this.optionalDetailsExpanded.set(expanded);
  }

  toggleOptionalDetails(): void {
    this.optionalDetailsExpanded.update((value) => !value);
  }

  expandOptionalDetails(): void {
    this.optionalDetailsExpanded.set(true);
  }

  collapseOptionalDetails(): void {
    this.optionalDetailsExpanded.set(false);
  }

  hasMissingRequiredPricing(): boolean {
    const mrp = Number(this.form.controls.mrp.value);
    const salesPrice = Number(this.form.controls.salesPrice.value);
    return mrp <= 0 || salesPrice <= 0;
  }

  showPricingGuard(): void {
    this.pricingGuardVisible.set(true);
  }

  clearPricingGuard(): void {
    this.pricingGuardVisible.set(false);
  }

  showPricingReviewRequired(): void {
    this.expandOptionalDetails();
    this.form.controls.mrp.markAsTouched();
    this.form.controls.salesPrice.markAsTouched();
    this.showPricingGuard();
  }

  submit(): void {
    this.tryAddRow();
  }

  tryAddRow(): boolean {
    if (!this.canSubmit()) {
      return false;
    }
    if (this.hasMissingRequiredPricing()) {
      this.showPricingReviewRequired();
      return false;
    }

    const row = this.state.buildDraftRow();
    if (!row) {
      this.state.form.markAllAsTouched();
      return false;
    }

    this.rowSubmitted.emit(row);
    this.rowAdded.emit(row);
    this.state.resetForm();
    this.clearPricingGuard();
    this.collapseOptionalDetails();
    return true;
  }

  populateFromRow(row: InventoryInboundDraftRow): void {
    this.state.loadDraftRow(row);
    this.expandOptionalDetails();
    this.clearPricingGuard();
  }

  resetForm(): void {
    this.state.resetForm();
    this.clearPricingGuard();
    this.collapseOptionalDetails();
  }

  async handleBarcode(barcode: string): Promise<'added' | 'review'> {
    if (!this.canSubmit()) {
      return 'review';
    }
    const scanResult = await this.state.prepareScannedRow(barcode);
    if (!this.canSubmit()) {
      return 'review';
    }
    if (scanResult.status !== 'added') {
      if (scanResult.status === 'missingPricing') {
        this.showPricingReviewRequired();
      }
      return 'review';
    }

    this.rowSubmitted.emit(scanResult.row);
    this.rowAdded.emit(scanResult.row);
    this.state.resetForm();
    this.clearPricingGuard();
    this.collapseOptionalDetails();
    return 'added';
  }

  onNameInput(event: Event): void {
    const query = (event.target as HTMLInputElement | null)?.value ?? '';
    this.nameSuggestionsOpen.set(true);
    this.onNameFilter({ query });
  }

  onNameFocus(): void {
    this.nameSuggestionsOpen.set(true);
    this.onNameFilter({ query: this.form.controls.itemName.value });
  }

  onNameBlur(): void {
    this.nameSuggestionsOpen.set(false);
    this.state.onItemNameBlur();
  }

  onNameSuggestionPick(name: string): void {
    this.form.controls.itemName.setValue(name);
    this.nameSuggestionsOpen.set(false);
    this.state.onNameSelected(name);
  }

  onSupplierInput(event: Event): void {
    const query = (event.target as HTMLInputElement | null)?.value ?? '';
    this.supplierSuggestionsOpen.set(true);
    this.onSupplierFilter({ query });
  }

  onSupplierFocus(): void {
    this.supplierSuggestionsOpen.set(true);
    this.onSupplierFilter({ query: this.form.controls.supplierName.value });
  }

  onSupplierBlur(): void {
    this.supplierSuggestionsOpen.set(false);
  }

  onSupplierSuggestionPick(supplier: string): void {
    this.form.controls.supplierName.setValue(supplier);
    this.supplierSuggestionsOpen.set(false);
    this.state.onSupplierSelected(supplier);
  }

  onNameFilter(event: BarcodeFilterEvent): void {
    this.state.onFilterName(event);
  }

  onBarcodeFilter(event: BarcodeFilterEvent): void {
    this.state.onFilterBarcode(event);
  }

  onSupplierFilter(event: BarcodeFilterEvent): void {
    this.state.onFilterSupplier(event);
  }

  requestScanner(): void {
    this.scannerRequested.emit();
    this.scanRequested.emit();
  }

  async onGenerateBarcode(): Promise<void> {
    const result = await this.state.generateBarcode();
    if ('error' in result) {
      return;
    }
    if (result.needsConfirm) {
      this.pendingGeneratedBarcode = result.barcode;
      this.barcodeReplaceConfirmVisible.set(true);
    }
  }

  confirmBarcodeReplace(): void {
    if (this.pendingGeneratedBarcode) {
      this.state.patchGeneratedBarcode(this.pendingGeneratedBarcode);
    }
    this.pendingGeneratedBarcode = null;
    this.barcodeReplaceConfirmVisible.set(false);
  }

  cancelBarcodeReplace(): void {
    this.pendingGeneratedBarcode = null;
    this.barcodeReplaceConfirmVisible.set(false);
  }
}
