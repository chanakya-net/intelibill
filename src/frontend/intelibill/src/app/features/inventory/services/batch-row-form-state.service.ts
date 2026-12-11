/* eslint-disable max-lines -- One form lifecycle coordinates scanner state, draft restoration and policy changes. */
import { type Subscription, filter, firstValueFrom, map } from 'rxjs';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { operatingAccessErrorKey } from '../../billing/status/operating-access-hint.service';
import { Injector, DestroyRef, Injectable, computed, effect, inject, signal } from '@angular/core';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { RemotePartySearch } from '../../../shared/models/remote-party-search';
import { supplierOptionLabel } from '../../../shared/models/party-directory.models';
import { SupplierService, type Supplier } from '../../suppliers/services/supplier.service';
import { ExpiryPolicyService } from '../../expiry/services/expiry-policy.service';
import type { ExpiryPolicy } from '../../expiry/services/expiry.models';
import { FormBuilder, Validators } from '@angular/forms';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import type { BarcodeFilterEvent } from '../components/barcode-field.component';

import type { HsnLookupResult, ProductDetailsDto } from '../services/inventory.models';
import { InventoryService } from '../services/inventory.service';
import { InventoryBatchDefaultsService } from './inventory-batch-defaults.service';
import { type InventoryInboundDraftRow, isPurchaseTaxModeConfirmed } from '../../../core/storage/inventory-draft-indexeddb.service';
import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import { InputValidators } from '../../../shared/forms/input-validation';

export type PrepareScannedRowResult =
  | { status: 'added'; row: InventoryInboundDraftRow }
  | { status: 'missingPricing' }
  | { status: 'review' };

@Injectable({ providedIn: 'root' })
export class BatchRowFormStateService {
  private readonly formBuilder = inject(FormBuilder);
  private readonly inventoryService = inject(InventoryService);
  private readonly gstContext = inject(ShopGstCatalogueContextService);
  readonly noGst = this.gstContext.noGst;
  private readonly batchDefaults = inject(InventoryBatchDefaultsService);
  private readonly catalogSync = inject(ProductCatalogSyncService);
  private readonly partyInjector = inject(Injector);
  private readonly partyContext = inject(ShopContextService);
  private readonly productTaxContext = computed(() => ({
    scope: this.partyContext.scope(),
    profile: this.gstContext.salesHsnLookupContext(),
  }));
  private readonly productTaxContext$ = toObservable(this.productTaxContext).pipe(
    takeUntilDestroyed(),
  );
  private readonly supplierSearch = new RemotePartySearch<Supplier>(
    (search) =>
      this.partyInjector.get(SupplierService).getDirectory({
        search,
        status: 'active',
        pageNumber: 1,
        pageSize: 20,
        includeSystem: true,
      }),
    () => this.partyContext.epoch(),
    (items) => this.supplierSuggestions.set(items.map(supplierOptionLabel)),
  );
  readonly selectedSupplier = signal<Supplier | null>(null);
  private restoredSupplierId: string | null = null;
  private restoredSupplierName: string | null = null;
  private restoreRevision = 0;
  private restoreSubscription: Subscription | undefined;
  readonly supplierSearchLoading = this.supplierSearch.loading;
  readonly supplierSearchError = this.supplierSearch.error;
  private readonly destroyRef = inject(DestroyRef);

  private readonly expiryPolicies = inject(ExpiryPolicyService);
  readonly expiryPolicy = signal<ExpiryPolicy | null>(null);
  readonly expiryDateError = signal('');
  private expiryLookup = 0;
  private loadExpiryPolicy(): void {
    const lookup = ++this.expiryLookup;
    const entry =
      this.catalogSync.findByBarcode(this.form.controls.barcode.value.trim()) ??
      this.catalogSync.findByName(this.form.controls.itemName.value.trim());
    this.expiryPolicy.set(null);
    this.expiryPolicies.read(entry?.itemId).subscribe({
      next: (value) => {
        if (lookup === this.expiryLookup) this.expiryPolicy.set(value.effectivePolicy);
      },
      error: () => {
        if (lookup === this.expiryLookup) this.expiryDateError.set('expiry.loadFailed');
      },
    });
  }
  private hsnLookupRevision = 0;
  private productLookupRevision = 0;
  readonly productLookupError = signal<string | null>(null);
  readonly loadingProduct = signal(false);
  readonly isLoadingHsn = signal(false);
  readonly barcodeGenerating = signal(false);
  readonly barcodeGenerateError = signal('');
  readonly selectedHsnCode = signal<string | null>(null);
  readonly hsnResult = signal<HsnLookupResult | null>(null);
  readonly pickerOpen = signal(false);
  pickerHsnCode: string | null = null;
  pickerTaxRate: string | null = null;
  readonly filteredPickerHsnOptions = signal<string[]>([]);
  readonly filteredPickerTaxOptions = signal<string[]>([]);
  readonly nameSuggestions = signal<string[]>([]);
  readonly barcodeSuggestions = signal<string[]>([]);
  readonly supplierSuggestions = signal<string[]>([]);
  readonly taxModeOptions = signal([
    { labelKey: 'inventory.withTax', value: true },
    { labelKey: 'inventory.withoutTax', value: false },
  ]);

  readonly pickerHsnOptions = computed(() => this.batchDefaults.hsnCodeOptions(this.hsnResult()));
  readonly pickerTaxOptions = computed(() => this.batchDefaults.taxRateOptions(this.hsnResult()));
  readonly suppliers = this.supplierSearch.items;
  readonly form = this.formBuilder.nonNullable.group(
    {
      itemName: ['', InputValidators.requiredText(180)],
      barcode: ['', InputValidators.requiredText(128)],
      itemDescription: ['', InputValidators.optionalText(1000)],
      uom: ['PCS', InputValidators.requiredText(32)],
      batchNumber: ['', InputValidators.requiredText(80)],
      quantity: [1, InputValidators.positiveNumber()],
      totalPurchaseCost: [0, InputValidators.nonNegativeNumber()],
      mrp: [0, InputValidators.nonNegativeNumber()],
      salesPrice: [0, InputValidators.nonNegativeNumber()],
      taxRatePercent: [0, InputValidators.percentage()],
      taxIncluded: [true],
      // How the purchase cost was quoted, chosen on its own: a supplier invoice can carry tax while
      // the shelf price does not. Null means unconfirmed and keeps the row from being added.
      purchaseTaxIncluded: [true as boolean | null, Validators.required],
      expiryDate: [''],
      manufacturingDate: [''],
      supplierName: [''],
      referenceNumber: ['', InputValidators.optionalText(120)],
      notes: ['', InputValidators.optionalText(320)],
    },
    {
      validators: InputValidators.fieldLessThanOrEqual('salesPrice', 'mrp', 'salesPriceExceedsMrp'),
    },
  );

  private clearHsnSelectionOnNextItemNameChange = false;

  constructor() {
    effect(() => {
      const rate = this.form.controls.taxRatePercent;
      if (this.noGst()) rate.disable({ emitEvent: false });
      else rate.enable({ emitEvent: false });
    });
    this.destroyRef.onDestroy(() => {
      this.supplierSearch.destroy();
      this.restoreSubscription?.unsubscribe();
    });
    this.partyContext.changes$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.supplierSearch.destroy();
      this.supplierSearch.items.set([]);
      this.supplierSuggestions.set([]);
      this.resetForm();
    });
    this.form.controls.supplierName.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        ++this.restoreRevision;
        this.restoreSubscription?.unsubscribe();
        this.selectedSupplier.set(null);
        this.restoredSupplierId = null;
        this.restoredSupplierName = null;
      });
    this.form.controls.itemName.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        this.clearProductLookup();
        if (this.clearHsnSelectionOnNextItemNameChange && value.trim().length > 0) {
          this.clearHsnSelection();
        }
      });

    this.form.controls.barcode.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.clearProductLookup();
        this.loadExpiryPolicy();
      });
    this.resetForm();
    this.loadExpiryPolicy();
    this.expiryPolicies.changed$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadExpiryPolicy());
  }

  onFilterName(event: BarcodeFilterEvent): void {
    this.nameSuggestions.set(this.catalogSync.filterByName(event.query).map((entry) => entry.name));
  }

  onFilterBarcode(event: BarcodeFilterEvent): void {
    this.barcodeSuggestions.set(
      this.catalogSync.filterByBarcode(event.query).map((entry) => entry.barcode),
    );
  }

  onNameSelected(name: string): void {
    const entry = this.catalogSync.findByName(name);
    if (!entry) {
      return;
    }

    this.form.controls.barcode.setValue(entry.barcode);
    void this.fetchProductDetails({ lookupHsnIfMissing: true });
  }

  onBarcodeSelected(barcode: string): void {
    const entry = this.catalogSync.findByBarcode(barcode);
    if (entry) {
      this.form.controls.itemName.setValue(entry.name);
    }

    void this.fetchProductDetails();
  }

  onBarcodeFocusOut(): void {
    void this.fetchProductDetails();
  }

  async onItemNameBlur(): Promise<void> {
    if (this.loadingProduct()) {
      return;
    }

    const profile = this.gstContext.salesHsnLookupContext();
    const itemName = this.form.controls.itemName.value.trim();
    if (!profile || itemName.length < 3) return;

    const revision = ++this.hsnLookupRevision;
    this.isLoadingHsn.set(true);
    try {
      const result = await this.batchDefaults.lookupHsn(itemName);
      if (revision !== this.hsnLookupRevision || profile !== this.gstContext.salesHsnLookupContext()
        || itemName !== this.form.controls.itemName.value.trim() || this.selectedHsnCode()) {
        return;
      }

      this.hsnResult.set(result);
      const suggestions = result.suggestions;
      if (suggestions.length === 1) {
        this.applyHsnSelection(
          suggestions[0].hsnCode,
          this.batchDefaults.formatTaxPercentage(suggestions[0].gstRate),
        );
        return;
      }

      if (suggestions.length > 0) {
        this.pickerHsnCode = suggestions[0].hsnCode;
        this.pickerTaxRate = this.batchDefaults.formatTaxPercentage(suggestions[0].gstRate);
        this.filteredPickerHsnOptions.set(this.pickerHsnOptions());
        this.filteredPickerTaxOptions.set(this.pickerTaxOptions());
        this.pickerOpen.set(true);
      }
    } catch {
      // Leave the form usable when lookup fails.
    } finally {
      if (revision === this.hsnLookupRevision) this.isLoadingHsn.set(false);
    }
  }

  applyHsnSelection(hsnCode: string, taxPercentage: string): void {
    if (this.noGst()) return;
    const taxRatePercent = this.batchDefaults.parseTaxPercentage(taxPercentage);
    this.selectedHsnCode.set(hsnCode);
    this.pickerHsnCode = hsnCode;
    this.pickerTaxRate = taxPercentage;
    this.form.controls.taxRatePercent.setValue(taxRatePercent);
    this.pickerOpen.set(false);
    this.clearHsnSelectionOnNextItemNameChange = true;
  }

  dismissPicker(): void {
    this.pickerOpen.set(false);
  }

  clearHsnSelection(): void {
    ++this.hsnLookupRevision;
    this.hsnResult.set(null);
    this.isLoadingHsn.set(false);
    this.selectedHsnCode.set(null);
    this.pickerOpen.set(false);
    this.pickerHsnCode = null;
    this.pickerTaxRate = null;
    this.clearHsnSelectionOnNextItemNameChange = false;
  }

  async onChangeHsnClick(): Promise<void> {
    const profile = this.gstContext.salesHsnLookupContext();
    const itemName = this.form.controls.itemName.value.trim();
    if (!profile || itemName.length < 3) return;

    this.selectedHsnCode.set(null);
    this.pickerOpen.set(false);
    this.clearHsnSelectionOnNextItemNameChange = false;

    const revision = ++this.hsnLookupRevision;
    this.isLoadingHsn.set(true);
    try {
      const result = await this.batchDefaults.lookupHsn(itemName);
      if (revision !== this.hsnLookupRevision || profile !== this.gstContext.salesHsnLookupContext()
        || itemName !== this.form.controls.itemName.value.trim()) return;
      this.hsnResult.set(result);
      const suggestions = result.suggestions;
      if (suggestions.length > 0) {
        this.pickerHsnCode = suggestions[0].hsnCode;
        this.pickerTaxRate = this.batchDefaults.formatTaxPercentage(suggestions[0].gstRate);
        this.filteredPickerHsnOptions.set(this.pickerHsnOptions());
        this.filteredPickerTaxOptions.set(this.pickerTaxOptions());
        this.pickerOpen.set(true);
      }
    } finally {
      if (revision === this.hsnLookupRevision) this.isLoadingHsn.set(false);
    }
  }

  filterPickerHsn(event: BarcodeFilterEvent): void {
    const filter = (event.query ?? '').toLowerCase();
    this.filteredPickerHsnOptions.set(
      this.pickerHsnOptions().filter((hsn) => hsn.toLowerCase().includes(filter)),
    );
  }

  filterPickerTax(event: BarcodeFilterEvent): void {
    const filter = (event.query ?? '').toLowerCase();
    this.filteredPickerTaxOptions.set(
      this.pickerTaxOptions().filter((taxPercentage) =>
        taxPercentage.toLowerCase().includes(filter),
      ),
    );
  }

  onFilterSupplier(event: BarcodeFilterEvent): void {
    this.supplierSearch.search(event.query);
  }

  onSupplierSelected(selection: string): void {
    const supplier = this.findSupplierByName(selection);
    if (!supplier || !supplier.isActive) return;
    ++this.restoreRevision;
    this.restoreSubscription?.unsubscribe();
    this.selectedSupplier.set(supplier);
    this.restoredSupplierId = supplier.supplierId;
    this.form.controls.supplierName.setValue(supplier.name, { emitEvent: false });
  }

  async generateBarcode(): Promise<{ needsConfirm: boolean; barcode: string } | { error: true }> {
    if (this.barcodeGenerating()) {
      return { error: true };
    }

    const scope = this.partyContext.scope();
    this.barcodeGenerating.set(true);
    this.barcodeGenerateError.set('');
    try {
      const result = await firstValueFrom(this.inventoryService.generateItemBarcode());
      if (scope !== this.partyContext.scope()) return { error: true };
      const currentBarcode = this.form.controls.barcode.value.trim();
      if (currentBarcode) {
        return { needsConfirm: true, barcode: result.barcode };
      }
      this.form.controls.barcode.setValue(result.barcode);
      return { needsConfirm: false, barcode: result.barcode };
    } catch (error) {
      if (scope === this.partyContext.scope()) {
        this.barcodeGenerateError.set(operatingAccessErrorKey(error) ?? 'inventory.generateBarcodeError');
      }
      return { error: true };
    } finally {
      this.barcodeGenerating.set(false);
    }
  }

  patchGeneratedBarcode(barcode: string): void {
    this.form.controls.barcode.setValue(barcode);
    this.barcodeGenerateError.set('');
  }

  async fetchProductDetails(options?: { lookupHsnIfMissing?: boolean }): Promise<{
    readonly patched: boolean;
    readonly hsnApplied: boolean;
    readonly taxContextResolved: boolean;
    readonly error: boolean;
  }> {
    this.clearProductLookup();
    const itemName = this.form.controls.itemName.value?.trim();
    const barcode = this.form.controls.barcode.value?.trim();
    if (!barcode) return { patched: false, hsnApplied: false, taxContextResolved: false, error: false };

    const revision = this.productLookupRevision;
    const scope = this.partyContext.scope();
    this.loadingProduct.set(true);
    let outcome: { patched: boolean; hsnApplied: boolean };
    let taxContextResolved: boolean;
    let profile: ReturnType<ShopGstCatalogueContextService['salesHsnLookupContext']>;
    try {
      const details = await firstValueFrom(
        this.inventoryService.getProductDetailsByNameOrBarcode(itemName || undefined, barcode),
      );
      let taxContext = this.productTaxContext();
      if (taxContext.scope === scope && taxContext.profile === undefined) {
        await firstValueFrom(
          this.productTaxContext$.pipe(
            map(() => this.productTaxContext()),
            filter((state) => state.scope !== scope || state.profile !== undefined),
          ),
          { defaultValue: null },
        );
        taxContext = this.productTaxContext();
      }
      if (taxContext.scope !== scope || revision !== this.productLookupRevision) {
        return { patched: false, hsnApplied: false, taxContextResolved: false, error: false };
      }
      profile = taxContext.profile;
      taxContextResolved = profile !== undefined && (!!profile || this.noGst());
      outcome = this.applyProductDetails(details, profile);
    } catch (error) {
      if (revision === this.productLookupRevision) {
        this.productLookupError.set(operatingAccessErrorKey(error));
      }
      return { patched: false, hsnApplied: false, taxContextResolved: false, error: true };
    } finally {
      if (revision === this.productLookupRevision) this.loadingProduct.set(false);
    }

    const canApplyProductDetails = () => profile && profile === this.gstContext.salesHsnLookupContext()
      && options?.lookupHsnIfMissing && !outcome.hsnApplied && !this.selectedHsnCode();
    if (canApplyProductDetails()) {
      await this.onItemNameBlur();
    }

    return { ...outcome, taxContextResolved, error: false };
  }

  private applyProductDetails(
    details: ProductDetailsDto,
    salesProfile: ReturnType<ShopGstCatalogueContextService['salesHsnLookupContext']>,
  ): { patched: boolean; hsnApplied: boolean } {
    this.loadExpiryPolicy();
    const patch = this.buildProductDetailsPatch(details, salesProfile);
    const patched = Object.keys(patch).length > 0;
    if (patched) {
      this.form.patchValue(patch);
      if (patch.supplierName !== undefined) {
        this.restoredSupplierId = details.supplierId;
        this.restoredSupplierName = patch.supplierName;
        this.selectedSupplier.set(null);
      }
    }
    if (salesProfile && details.hsnCode) {
      this.hsnResult.set(null);
      this.selectedHsnCode.set(details.hsnCode);
      this.pickerOpen.set(false);
      this.clearHsnSelectionOnNextItemNameChange = true;
    }
    return { patched, hsnApplied: !!salesProfile && !!details.hsnCode };
  }

  private clearProductLookup(): void {
    ++this.productLookupRevision;
    this.productLookupError.set(null);
    this.loadingProduct.set(false);
  }

  canAutoAddScannedRow(): boolean {
    const itemName = this.form.controls.itemName.value.trim();
    const barcode = this.form.controls.barcode.value.trim();
    const uom = this.form.controls.uom.value.trim();
    const mrp = Number(this.form.controls.mrp.value);
    const salesPrice = Number(this.form.controls.salesPrice.value);

    return itemName.length > 0 && barcode.length > 0 && uom.length > 0 && mrp > 0 && salesPrice > 0;
  }

  hasScannedRowWithMissingPricing(): boolean {
    const itemName = this.form.controls.itemName.value.trim();
    const barcode = this.form.controls.barcode.value.trim();
    const uom = this.form.controls.uom.value.trim();
    const mrp = Number(this.form.controls.mrp.value);
    const salesPrice = Number(this.form.controls.salesPrice.value);

    if (itemName.length === 0 || barcode.length === 0 || uom.length === 0) return false;
    return !Number.isFinite(mrp) || !Number.isFinite(salesPrice) || mrp <= 0 || salesPrice <= 0;
  }

  async prepareScannedRow(barcode: string): Promise<PrepareScannedRowResult> {
    const normalizedBarcode = barcode.trim();
    if (!normalizedBarcode) {
      return { status: 'review' };
    }

    const catalogEntry = this.catalogSync.findByBarcode(normalizedBarcode);
    this.form.controls.barcode.setValue(normalizedBarcode);
    this.form.controls.barcode.markAsDirty();

    if (catalogEntry) {
      this.form.controls.itemName.setValue(catalogEntry.name);
    }

    const lookup = await this.fetchProductDetails();
    if (lookup.taxContextResolved && this.canAutoAddScannedRow()) {
      const row = this.buildDraftRow();
      return row ? { status: 'added', row } : { status: 'review' };
    }

    if (this.hasScannedRowWithMissingPricing()) {
      return { status: 'missingPricing' };
    }

    return { status: 'review' };
  }

  buildDraftRow(): InventoryInboundDraftRow | null {
    this.expiryDateError.set('');
    const expiry = this.form.controls.expiryDate.value;
    const manufacturing = this.form.controls.manufacturingDate.value;
    if (!this.expiryPolicy()) {
      this.expiryDateError.set('expiry.loadFailed');
      return null;
    }
    // eslint-disable-next-line @typescript-eslint/no-non-null-assertion -- The policy load gate precedes the expiry requirement check.
    if (this.expiryPolicy()!.expiryRequired && !expiry) {
      this.expiryDateError.set('expiry.receiptRequired');
      return null;
    }
    if (expiry && manufacturing && manufacturing > expiry) {
      this.expiryDateError.set('expiry.dateOrder');
      return null;
    }
    if (this.form.invalid) {
      return null;
    }

    const purchaseTaxIncluded = this.form.controls.purchaseTaxIncluded.value;
    if (purchaseTaxIncluded === null) {
      return null;
    }

    const supplierId = this.resolveSupplierId(this.form.controls.supplierName.value);
    return {
      clientRowId: this.createRowId(),
      itemName: this.form.controls.itemName.value.trim(),
      barcode: this.form.controls.barcode.value.trim(),
      itemDescription: this.nullable(this.form.controls.itemDescription.value),
      uom: this.form.controls.uom.value.trim(),
      batchNumber: this.form.controls.batchNumber.value.trim(),
      quantity: Number(this.form.controls.quantity.value),
      totalPurchaseCost: Number(this.form.controls.totalPurchaseCost.value),
      mrp: Number(this.form.controls.mrp.value),
      salesPrice: Number(this.form.controls.salesPrice.value),
      taxRatePercent: this.noGst() ? 0 : Number(this.form.controls.taxRatePercent.value),
      taxIncluded: !this.noGst() && this.form.controls.taxIncluded.value,
      purchaseTaxIncluded,
      purchaseTaxModeConfirmed: true,
      hsnCode: this.noGst() ? null : this.selectedHsnCode(),
      expiryDate: this.nullable(this.form.controls.expiryDate.value),
      manufacturingDate: this.nullable(this.form.controls.manufacturingDate.value),
      supplierId,
      referenceNumber: this.nullable(this.form.controls.referenceNumber.value),
      notes: this.nullable(this.form.controls.notes.value),
      performedAt: new Date().toISOString(),
    };
  }

  loadDraftRow(row: InventoryInboundDraftRow): void {
    ++this.restoreRevision;
    this.restoreSubscription?.unsubscribe();
    this.selectedSupplier.set(null);

    this.form.setValue({
      itemName: row.itemName,
      barcode: row.barcode,
      itemDescription: row.itemDescription ?? '',
      uom: row.uom,
      batchNumber: row.batchNumber,
      quantity: row.quantity,
      totalPurchaseCost: row.totalPurchaseCost,
      mrp: row.mrp,
      salesPrice: row.salesPrice,
      taxRatePercent: row.taxRatePercent,
      // A row can reach here without a sales mode; the form cannot take a missing value.
      taxIncluded: row.taxIncluded ?? true,
      // Drafts stored by earlier releases either lack the purchase mode or carry one silently copied
      // from the sales mode; both stay unconfirmed until the user chooses it here.
      purchaseTaxIncluded: isPurchaseTaxModeConfirmed(row)
        ? (row.purchaseTaxIncluded ?? null)
        : null,
      expiryDate: row.expiryDate ?? '',
      manufacturingDate: row.manufacturingDate ?? '',
      supplierName:
        this.getSupplierDisplayName(row.supplierId) === '-'
          ? ''
          : this.getSupplierDisplayName(row.supplierId),
      referenceNumber: row.referenceNumber ?? '',
      notes: row.notes ?? '',
    });

    this.restoredSupplierId = row.supplierId;
    this.restoredSupplierName = null;
    if (row.supplierId) {
      const revision = this.restoreRevision;
      const epoch = this.partyContext.epoch();
      this.restoreSubscription = this.partyInjector
        .get(SupplierService)
        .getSupplier(row.supplierId)
        .subscribe({
          next: (supplier) => {
            if (revision !== this.restoreRevision || epoch !== this.partyContext.epoch()) return;
            this.selectedSupplier.set(supplier);
            this.form.controls.supplierName.setValue(supplier.name, { emitEvent: false });
          },
          error: () => {},
        });
    }
    this.selectedHsnCode.set(row.hsnCode ?? null);
    this.pickerHsnCode = row.hsnCode ?? null;
    this.pickerTaxRate = row.taxRatePercent.toString();
    this.clearHsnSelectionOnNextItemNameChange = row.hsnCode != null;
    this.pickerOpen.set(false);
  }

  resetForm(): void {
    this.clearProductLookup();
    ++this.restoreRevision;
    this.restoreSubscription?.unsubscribe();
    this.selectedSupplier.set(null);
    this.restoredSupplierId = null;
    this.restoredSupplierName = null;

    this.form.reset({
      itemName: '',
      barcode: '',
      itemDescription: '',
      uom: 'PCS',
      batchNumber: '',
      quantity: 1,
      totalPurchaseCost: 0,
      mrp: 0,
      salesPrice: 0,
      taxRatePercent: 0,
      taxIncluded: true,
      purchaseTaxIncluded: true,
      expiryDate: '',
      manufacturingDate: '',
      supplierName: '',
      referenceNumber: '',
      notes: '',
    });

    this.form.controls.batchNumber.setValue(this.batchDefaults.generateBatchNumber());
    this.clearHsnSelection();
    this.pickerHsnCode = null;
    this.pickerTaxRate = null;
  }

  getSupplierDisplayName(supplierId: string | null): string {
    if (!supplierId) {
      return '-';
    }

    return (
      (this.selectedSupplier()?.supplierId === supplierId
        ? this.selectedSupplier()?.name
        : this.suppliers().find((supplier) => supplier.supplierId === supplierId)?.name) ??
      supplierId
    );
  }

  // eslint-disable-next-line complexity -- Keep existing row values and catalog defaults in their original precedence.
  private buildProductDetailsPatch(
    details: ProductDetailsDto,
    salesProfile: ReturnType<ShopGstCatalogueContextService['salesHsnLookupContext']>,
  ): Partial<{
    itemName: string;
    itemDescription: string;
    uom: string;
    totalPurchaseCost: number;
    mrp: number;
    salesPrice: number;
    supplierName: string;
    hsnCode: string;
    taxIncluded: boolean;
    purchaseTaxIncluded: boolean;
    taxRatePercent: number;
  }> {
    const patch: Partial<{
      itemName: string;
      itemDescription: string;
      uom: string;
      totalPurchaseCost: number;
      mrp: number;
      salesPrice: number;
      supplierName: string;
      hsnCode: string;
      taxIncluded: boolean;
      purchaseTaxIncluded: boolean;
      taxRatePercent: number;
    }> = {};

    const currentItemName = this.form.controls.itemName.value.trim();
    if (!currentItemName && !this.form.controls.itemName.dirty && details.name) {
      patch.itemName = details.name;
    }

    if (!this.form.controls.itemDescription.dirty) {
      patch.itemDescription = details.description || '';
    }

    if (!this.form.controls.uom.dirty && details.uom?.trim().length) {
      patch.uom = details.uom;
    }

    if (!this.form.controls.totalPurchaseCost.dirty) {
      patch.totalPurchaseCost = Number(
        (details.costPrice * Number(this.form.controls.quantity.value)).toFixed(2),
      );
    }

    if (!this.form.controls.mrp.dirty) {
      patch.mrp = details.mrp;
    }

    if (!this.form.controls.salesPrice.dirty) {
      patch.salesPrice = details.salesPrice;
    }

    if (!this.form.controls.supplierName.dirty && details.supplierName) {
      patch.supplierName = details.supplierName;
    }

    if (salesProfile && !this.form.controls.taxIncluded.dirty && details.taxIncluded !== null) {
      patch.taxIncluded = details.taxIncluded;
    }

    // The latest receipt's cost is filled above; its purchase mode goes with it so the two agree.
    if (!this.form.controls.purchaseTaxIncluded.dirty && details.purchaseTaxIncluded != null) {
      patch.purchaseTaxIncluded = details.purchaseTaxIncluded;
    }

    if (salesProfile && !this.form.controls.taxRatePercent.dirty && details.taxRatePercent !== null) {
      patch.taxRatePercent = details.taxRatePercent;
    }

    return patch;
  }

  private nullable(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }

  private resolveSupplierId(value: string): string | null {
    const normalized = value.trim();
    if (!normalized) return null;
    const selected = this.selectedSupplier();
    if (selected && (normalized === selected.name || normalized === supplierOptionLabel(selected)))
      return selected.supplierId;
    if (
      this.restoredSupplierId &&
      (normalized === this.restoredSupplierId || normalized === this.restoredSupplierName)
    )
      return this.restoredSupplierId;
    return this.findSupplierByName(normalized)?.supplierId ?? null;
  }

  private findSupplierByName(name: string): Supplier | undefined {
    const normalized = name.trim().toLowerCase();
    const matches = this.suppliers().filter(
      (supplier) => supplierOptionLabel(supplier).toLowerCase() === normalized,
    );
    return matches.length === 1 ? matches[0] : undefined;
  }

  private createRowId(): string {
    if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
      return crypto.randomUUID();
    }

    return `${Date.now()}-${Math.floor(Math.random() * 1000000)}`;
  }
}
