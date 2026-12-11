/* eslint-disable max-lines -- Receipt recovery and edits share one dialog generation and draft revision. */
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import type { LocalizedError } from '../../../core/i18n/api-error-message.service';
import { ExpiryPolicyService } from '../../expiry/services/expiry-policy.service';
import { CommonModule, DOCUMENT } from '@angular/common';
import {
  type OnChanges,
  type OnDestroy,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  effect,
  Output,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { type FormArray, FormBuilder, ReactiveFormsModule, Validators, type AbstractControl } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePlus, LucideRefreshCw, LucideSearch, LucideTrash } from '@lucide/angular';
import { type Subscription, filter, firstValueFrom } from 'rxjs';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ReceivingDraftService } from '../services/receiving-draft.service';
import type {
  ReceivingCommand,
  ReceivingCorrelation,
  ReceivingDraftRecord,
  ReceivingEditableDraft,
  ReceivingRowError,
} from '../services/receiving.models';
import { PurchaseOrdersFacade } from '../state/purchase-orders.facade';

import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import { InventoryBarcodeFieldComponent } from '../../inventory/components/barcode-field.component';
import type { PurchaseOrderDetail, PurchaseOrderLine } from '../services/purchase-order.service';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import { InventoryBatchDefaultsService } from '../../inventory/services/inventory-batch-defaults.service';
import { InventoryService } from '../../inventory/services/inventory.service';
import { InputValidators } from '../../../shared/forms/input-validation';

let receivingInstance = 0;

@Component({
  selector: 'app-receive-purchase-order-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DefinitionAccessNoticeComponent,
    CommonModule,
    ReactiveFormsModule,
    TranslocoPipe,
    IbButtonDirective,
    IbDialogComponent,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    LucideTrash,
    InventoryBarcodeFieldComponent,
  ],
  templateUrl: './receive-purchase-order-dialog.component.html',
  styleUrl: './receive-purchase-order-dialog.component.scss',
})
export class ReceivePurchaseOrderDialogComponent implements OnChanges, OnDestroy {
  private readonly fb = inject(FormBuilder);
  private readonly batchDefaults = inject(InventoryBatchDefaultsService);
  private readonly inventoryService = inject(InventoryService);
  private readonly catalogSync = inject(ProductCatalogSyncService);
  private readonly drafts = inject(ReceivingDraftService);
  private readonly context = inject(ShopContextService);
  private readonly gstContext = inject(ShopGstCatalogueContextService);
  protected readonly noGst = this.gstContext.noGst;
  private readonly salesHsnProfile$ = toObservable(this.gstContext.salesHsnLookupContext).pipe(
    filter(profile => profile !== undefined),
    takeUntilDestroyed(),
  );
  private readonly facade = inject(PurchaseOrdersFacade);
  private readonly document = inject(DOCUMENT);
  protected readonly access = inject(OperatingAccessHintService);
  protected readonly status = signal<'editing' | 'sending' | 'unknown' | 'confirmed'>('editing');
  protected readonly localizedError = signal<LocalizedError | undefined>(undefined);
  protected readonly errorMessage = signal('');
  protected readonly rowErrors = signal<readonly ReceivingRowError[]>([]);
  protected readonly loading = signal(false);
  protected readonly recoveryOnly = signal(false);
  private owner: ShopScope | null = null;
  private record: ReceivingDraftRecord | null = null;
  private readonly correlationSignal = signal<ReceivingCorrelation | null>(null);
  private get correlation() {
    return this.correlationSignal();
  }
  private set correlation(value: ReceivingCorrelation | null) {
    this.correlationSignal.set(value);
  }
  private initializedPo = '';
  private saveQueue: Promise<void> = Promise.resolve();
  private saveFailed = false;
  private valueChanges?: Subscription;
  private unregisterLeave?: () => void;
  private unregisterDetach?: () => void;
  private generation = 0;
  private closing = false;
  private readonly revisions = new Map<string, number>();
  private handlingResult = '';

  private readonly onDocumentEscape = (event: KeyboardEvent): void => {
    if (event.key !== 'Escape' || !this.visible) return;
    const panes = this.document.querySelectorAll('.cdk-overlay-pane.ib-modal-pane');
    const topPane = panes[panes.length - 1];
    if (topPane && !topPane.classList.contains('receive-purchase-order-dialog')) return;
    event.preventDefault();
    event.stopPropagation();
    void this.hide();
  };

  constructor() {
    this.document.addEventListener('keydown', this.onDocumentEscape, true);
    effect(() => {
      this.noGst();
      for (const row of this.lines.controls) {
        row.controls.taxRatePercent.updateValueAndValidity({ emitEvent: false });
      }
    });
    effect(() => {
      const correlation = this.correlation;
      if (!correlation) return;
      const result = this.facade.receivingState(correlation);
      if (!result || !this.current() || this.handlingResult === JSON.stringify(result)) return;
      this.handlingResult = JSON.stringify(result);
      if (result.status === 'confirmed') {
        this.status.set('confirmed');
        void this.closeConfirmed();
      } else if (result.status === 'rejected' || result.status === 'unknown') {
        this.errorMessage.set(result.errorMessage);
        this.localizedError.set(result.localizedError);
        this.rowErrors.set(result.rowErrors);
        this.status.set(result.status === 'rejected' ? 'editing' : 'unknown');
        void this.reloadSettled(result.status === 'rejected');
      } else this.loading.set(true);
    });
  }

  private readonly expiryPolicies = inject(ExpiryPolicyService);
  @Input({ required: true }) order!: PurchaseOrderDetail;
  private readonly visibleSignal = signal(false);
  @Input() get visible(): boolean {
    return this.visibleSignal();
  }
  set visible(value: boolean) {
    this.visibleSignal.set(value);
  }
  @Input() submitting = false;
  @Output() readonly visibleChange = new EventEmitter<boolean>();
  @Output() readonly closed = new EventEmitter<void>();
  @Output() readonly receive = new EventEmitter<ReceivingCommand>();

  protected receivableLines: PurchaseOrderLine[] = [];
  protected readonly taxLookupLoading = signal<Record<string, boolean>>({});
  protected readonly lineSearch = signal('');
  protected readonly barcodeSuggestions = signal<Record<string, readonly string[]>>({});
  protected readonly barcodeGenerating = signal<Record<string, boolean>>({});
  protected readonly barcodeGenerateErrors = signal<Record<string, string>>({});
  protected readonly barcodeReplaceConfirmVisible = signal<Record<string, boolean>>({});
  private readonly pendingGeneratedBarcode = new Map<string, string>();

  protected readonly form = this.fb.nonNullable.group({
    referenceNumber: [''],
    notes: [''],
    lines: this.fb.array([this.createLineGroup()]),
  });

  protected get lines(): FormArray<
    ReturnType<ReceivePurchaseOrderDialogComponent['createLineGroup']>
  > {
    return this.form.controls.lines;
  }

  ngOnChanges(): void {
    if (!this.order) return;
    this.receivableLines = [...this.order.lines];
    if (!this.canReceiveNew()) this.form.disable({ emitEvent: false });
    if (this.visible && this.initializedPo !== this.order.purchaseOrderId) {
      this.recoveryOnly.set(!!this.access.blockingMessage());
      void this.initialize();
    }
  }

  ngOnDestroy(): void {
    this.document.removeEventListener('keydown', this.onDocumentEscape, true);
    void this.flush();
    this.generation++;
    this.valueChanges?.unsubscribe();
    this.unregisterLeave?.();
    this.unregisterDetach?.();
  }

  protected canClose(): boolean {
    return (
      !this.closing &&
      !this.submitting &&
      this.status() !== 'sending' &&
      (!this.loading() || !!this.record?.pending)
    );
  }

  protected busy(): boolean {
    return this.closing || this.loading() || this.status() === 'sending';
  }
  protected frozen(): boolean {
    return this.closing || this.loading() || this.status() !== 'editing' ||
      this.recoveryOnly() || !this.canReceiveNew() || !!this.access.blockingMessage();
  }
  protected canReceiveNew(): boolean {
    return this.order.status === 'Placed' || this.order.status === 'PartiallyReceived';
  }
  private current(): boolean {
    return (
      !!this.owner &&
      this.context.isCurrent(this.owner) &&
      this.context.epoch() === this.owner.epoch
    );
  }
  private readonly accessibilityPrefix = `receiving-${++receivingInstance}`;
  protected fieldId(rowId: string, field: string | undefined): string {
    return `${this.accessibilityPrefix}-${rowId}-${field}`;
  }
  protected fieldDescription(rowId: string, field: string): string | undefined {
    return (
      this.errorsFor(rowId)
        .flatMap((error, index) =>
          error.field === field ? [this.fieldId(rowId, field) + '-error-' + index] : [],
        )
        .join(' ') || undefined
    );
  }

  protected errorsFor(id: string): readonly ReceivingRowError[] {
    return this.rowErrors().filter((error) => error.clientLineId === id);
  }

  // eslint-disable-next-line complexity -- Preserve initialization order for recovered and editable receipts.
  private async initialize(): Promise<void> {
    this.valueChanges?.unsubscribe();
    this.unregisterLeave?.();
    this.unregisterDetach?.();
    const generation = ++this.generation;
    this.initializedPo = this.order.purchaseOrderId;
    this.owner = this.context.scope();
    this.record = null;
    this.correlation = null;
    this.loading.set(true);
    this.status.set('editing');
    this.saveFailed = false;
    this.errorMessage.set('');
    this.localizedError.set(undefined);
    this.rowErrors.set([]);
    this.lines.clear({ emitEvent: false });
    this.order.lines
      .filter((line) => this.remainingFor(line.lineId) > 0)
      .forEach((line) => this.lines.push(this.createLineGroup(line), { emitEvent: false }));
    this.form.disable({ emitEvent: false });
    if (!this.owner) {
      this.errorMessage.set('purchaseOrders.receiving.scopeError');
      this.loading.set(false);
      return;
    }
    const owner = this.owner;
    const poId = this.initializedPo;
    this.unregisterLeave = this.context.onLeave(async () => {
      if (this.busy()) return false;
      return this.flush();
    });
    this.unregisterDetach = this.context.onDetach(() => {
      const saved = this.flush();
      this.generation++;
      this.visible = false;
      this.form.disable({ emitEvent: false });
      this.valueChanges?.unsubscribe();
      this.owner = null;
      this.lines.clear({ emitEvent: false });
      this.form.reset({ referenceNumber: '', notes: '' }, { emitEvent: false });
      return saved;
    });
    try {
      const stored = await this.drafts.load(owner, poId);
      if (generation !== this.generation || !this.current()) return;
      this.record = stored;
      this.revisions.set(JSON.stringify([owner.userId, owner.shopId, poId]), stored?.revision ?? 0);
      if (stored) this.restore(stored.draft);
      if (stored?.confirmedOperationId) {
        this.status.set('confirmed');
        this.form.disable({ emitEvent: false });
      } else if (stored?.pending) {
        this.status.set('unknown');
        this.form.disable({ emitEvent: false });
        this.correlation = {
          scope: owner,
          purchaseOrderId: poId,
          operationId: stored.pending.operationId,
        };
      } else if (!this.recoveryOnly()) {
        if (this.canReceiveNew()) this.form.enable({ emitEvent: false });
        this.valueChanges = this.form.valueChanges.subscribe(() => this.queueSave());
        if (!stored) void this.lookupInitialTaxDefaults(generation);
      }
    } catch {
      if (generation === this.generation) {
        this.saveFailed = !this.recoveryOnly();
        this.errorMessage.set(this.recoveryOnly()
          ? 'purchaseOrders.receiving.loadError'
          : 'purchaseOrders.receiving.storageError');
      }
    } finally {
      if (generation === this.generation) this.loading.set(false);
    }
  }

  private restore(draft: ReceivingEditableDraft): void {
    this.form.patchValue(
      { referenceNumber: draft.referenceNumber, notes: draft.notes },
      { emitEvent: false },
    );
    this.lines.clear({ emitEvent: false });
    for (const line of draft.lines) {
      const row = this.createLineGroup();
      row.patchValue(
        {
          ...line,
          quantity: line.quantity as number,
          totalPurchaseCost: line.totalPurchaseCost as number,
          mrp: line.mrp as number,
          salesPrice: line.salesPrice as number,
          taxRatePercent: line.taxRatePercent as number,
          expiryDate: line.expiryDate ?? null,
          manufacturingDate: line.manufacturingDate ?? null,
        },
        { emitEvent: false },
      );
      this.lines.push(row, { emitEvent: false });
    }
  }
  private editable(): ReceivingEditableDraft {
    const value = this.form.getRawValue();
    return {
      referenceNumber: value.referenceNumber,
      notes: value.notes,
      receivedAt: this.record?.draft.receivedAt ?? null,
      lines: value.lines.map((line) => ({
        ...line,
        expiryDate: this.toIsoDateOrNull(line.expiryDate),
        manufacturingDate: this.toIsoDateOrNull(line.manufacturingDate),
      })),
    };
  }
  private toIsoDateOrNull(value: Date | string | null | undefined): string | null {
    if (!value) {
      return null;
    }
    return typeof value === 'string' ? value.trim() || null : formatLocalIsoDate(value);
  }
  private queueSave(): void {
    if (!this.owner || this.recoveryOnly() || this.status() !== 'editing' || this.loading()) return;
    const draft = this.editable();
    const owner = this.owner;
    const poId = this.initializedPo;
    const generation = this.generation;
    const key = JSON.stringify([owner.userId, owner.shopId, poId]);
    this.saveQueue = this.saveQueue.then(async () => {
      try {
        const saved = await this.drafts.save(owner, poId, draft, this.revisions.get(key) ?? 0);
        this.revisions.set(key, saved.revision);
        if (generation === this.generation) {
          this.record = saved;
          this.saveFailed = false;
        }
      } catch {
        if (generation === this.generation) {
          this.saveFailed = true;
          this.errorMessage.set('purchaseOrders.receiving.storageError');
        }
      }
    });
  }
  private async flush(): Promise<boolean> {
    if (this.status() === 'editing' && !this.loading()) this.queueSave();
    await this.saveQueue;
    return !this.saveFailed;
  }
  private async reloadSettled(editable: boolean): Promise<void> {
    const generation = this.generation;
    this.loading.set(true);
    try {
      // Settled receipts reload only within the initialized owner scope.
      // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
      const record = await this.drafts.load(this.owner!, this.initializedPo);
      if (generation !== this.generation || !this.current()) return;
      this.record = record;
      this.revisions.set(
        // Settled receipts reload only within the initialized owner scope.
        // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
        JSON.stringify([this.owner!.userId, this.owner!.shopId, this.initializedPo]),
        record?.revision ?? 0,
      );
      if (record?.confirmedOperationId === this.correlation?.operationId) {
        this.status.set('confirmed');
        await this.closeConfirmed();
        return;
      }
      const canResumeEditing = () => editable && !this.recoveryOnly() && this.canReceiveNew() &&
          !record?.pending && !record?.confirmedOperationId;
      if (canResumeEditing()) {
        this.form.enable({ emitEvent: false });
        this.valueChanges?.unsubscribe();
        this.valueChanges = this.form.valueChanges.subscribe(() => this.queueSave());
      } else this.form.disable({ emitEvent: false });
    } catch {
      if (generation === this.generation) {
        this.status.set('unknown');
        this.errorMessage.set('purchaseOrders.receiving.storageError');
      }
    } finally {
      if (generation === this.generation) this.loading.set(false);
    }
  }
  private async closeConfirmed(): Promise<void> {
    const owner = this.owner;
    const poId = this.initializedPo;
    const confirmedOperationId = () => this.correlation?.operationId ?? this.record?.confirmedOperationId;
    const operationId = confirmedOperationId();
    const generation = this.generation;
    if (!owner || !operationId) return;
    const sameLifetime = () =>
      generation === this.generation &&
      this.visible &&
      this.current() &&
      this.initializedPo === poId &&
      (this.correlation?.operationId ?? this.record?.confirmedOperationId) === operationId;
    if (!sameLifetime()) return;
    this.loading.set(true);
    let proven = false;
    try {
      const record = await this.drafts.load(owner, poId);
      if (!sameLifetime()) return;
      // A different live record is a replacement, never cleanup authority. If another tab has
      // already deleted this tombstone, its immutable operation-specific proof is required.
      proven = record
        ? record.confirmedOperationId === operationId
        : await this.drafts.isConfirmed(owner, poId, operationId);
      if (!sameLifetime()) return;
      if (!proven) {
        this.status.set('unknown');
        this.errorMessage.set('purchaseOrders.receiving.lookupFailed');
        this.form.disable({ emitEvent: false });
        return;
      }
      await this.drafts.clearConfirmed(owner, poId, operationId);
      if (sameLifetime()) this.close();
    } catch {
      if (!sameLifetime()) return;
      if (proven)
        this.close(); // Failed cleanup retains the already verified tombstone/proof.
      else {
        this.status.set('unknown');
        this.errorMessage.set('purchaseOrders.receiving.storageError');
      }
    } finally {
      if (sameLifetime()) this.loading.set(false);
    }
  }

  protected filteredLineIndexes(): number[] {
    const searchTerm = this.lineSearch().trim().toLocaleLowerCase();
    return this.lines.controls
      .map((row, index) => ({ index, line: this.findLine(row.controls.purchaseOrderLineId.value) }))
      .filter(
        ({ line }) => !searchTerm || line?.description.toLocaleLowerCase().includes(searchTerm),
      )
      .map(({ index }) => index);
  }

  protected remainingFor(lineId: string): number {
    const line = this.receivableLines.find((item) => item.lineId === lineId);
    return line?.remainingQuantity ?? line?.expectedQuantity ?? 0;
  }

  protected remainingError(): boolean {
    const totals = new Map<string, number>();
    for (const row of this.lines.controls) {
      const id = row.controls.purchaseOrderLineId.value;
      const quantity = row.controls.quantity.value;
      if (!Number.isInteger(quantity) || quantity <= 0) return true;
      totals.set(id, (totals.get(id) ?? 0) + quantity);
    }
    return [...totals].some(([id, total]) => total > this.remainingFor(id));
  }
  protected duplicateLotError(): boolean {
    const identities = this.lines.controls.map((row) =>
      JSON.stringify([
        this.findLine(row.controls.purchaseOrderLineId.value)?.itemId,
        row.controls.batchNumber.value.trim(),
      ]),
    );
    return new Set(identities).size !== identities.length;
  }
  protected addLine(): void {
    if (this.frozen()) return;
    const line =
      this.findLine(this.lines.at(this.lines.length - 1)?.controls.purchaseOrderLineId.value) ??
      this.receivableLines.find((line) => this.remainingFor(line.lineId) > 0);
    if (!line) return;
    const row = this.createLineGroup(line);
    row.controls.quantity.setValue(1, { emitEvent: false });
    row.controls.totalPurchaseCost.setValue(line.unitCost, { emitEvent: false });
    this.lines.push(row);
    void this.applyTaxDefault(this.lines.length - 1);
  }

  protected removeLine(index: number): void {
    if (!this.frozen() && this.lines.length > 1) this.lines.removeAt(index);
  }

  protected onLineSelectionChange(index: number): void {
    if (this.frozen()) return;
    const row = this.lines.at(index);
    const line = this.findLine(row.controls.purchaseOrderLineId.value);
    if (!line) {
      return;
    }

    const remaining = line.remainingQuantity ?? line.expectedQuantity;
    if (!row.controls.quantity.dirty) {
      row.controls.quantity.setValue(remaining);
    }
    if (!row.controls.totalPurchaseCost.dirty) {
      row.controls.totalPurchaseCost.setValue((line.unitCost ?? 0) * remaining);
    }
    if (!row.controls.batchNumber.value.trim()) {
      row.controls.batchNumber.setValue(this.batchDefaults.generateBatchNumber());
    }
    if (!row.controls.barcode.dirty) {
      row.controls.barcode.setValue(this.barcodeForLine(line));
    }
    void this.applyTaxDefault(index);
  }

  protected onBarcodeFilter(index: number, event: { query: string }): void {
    this.setRecord(
      this.barcodeSuggestions,
      index,
      this.catalogSync.filterByBarcode(event.query).map((entry) => entry.barcode),
    );
  }

  protected onBarcodeSelected(index: number, barcode: string): void {
    if (this.frozen()) return;
    const row = this.lines.at(index);
    row.controls.barcode.setValue(barcode);
    row.controls.barcode.markAsDirty();
  }

  protected barcodeSuggestionsFor(index: number): string[] {
    return [...(this.barcodeSuggestions()[this.rowKey(index)] ?? [])];
  }

  protected isBarcodeGenerating(index: number): boolean {
    return this.barcodeGenerating()[this.rowKey(index)] ?? false;
  }

  protected barcodeGenerateErrorFor(index: number): string {
    return this.barcodeGenerateErrors()[this.rowKey(index)] ?? '';
  }

  protected isBarcodeReplaceConfirmVisible(index: number): boolean {
    return this.barcodeReplaceConfirmVisible()[this.rowKey(index)] ?? false;
  }

  protected async generateBarcode(index: number): Promise<void> {
    const row = this.lines.at(index);
    if (this.frozen() || !row || this.barcodeGenerating()[this.rowKey(index)]) {
      return;
    }

    const original = row.getRawValue();
    const generation = this.generation;
    this.setRecord(this.barcodeGenerating, index, true);
    this.setRecord(this.barcodeGenerateErrors, index, '');
    try {
      const barcode = (
        await firstValueFrom(this.inventoryService.generateItemBarcode())
      ).barcode.trim();
      if (
        this.frozen() ||
        generation !== this.generation ||
        !this.lines.controls.includes(row) ||
        JSON.stringify(row.getRawValue()) !== JSON.stringify(original)
      )
        return;
      index = this.lines.controls.indexOf(row);
      if (!barcode) {
        this.setRecord(this.barcodeGenerateErrors, index, 'inventory.generateBarcodeError');
        return;
      }

      if (row.controls.barcode.value.trim()) {
        this.pendingGeneratedBarcode.set(this.rowKey(index), barcode);
        this.setRecord(this.barcodeReplaceConfirmVisible, index, true);
        return;
      }

      row.controls.barcode.setValue(barcode);
      row.controls.barcode.markAsDirty();
    } catch {
      const live = this.lines.controls.indexOf(row);
      if (live >= 0 && generation === this.generation && !this.frozen())
        this.setRecord(this.barcodeGenerateErrors, live, 'inventory.generateBarcodeError');
    } finally {
      const live = this.lines.controls.indexOf(row);
      if (live >= 0) this.setRecord(this.barcodeGenerating, live, false);
    }
  }

  protected confirmBarcodeReplace(index: number): void {
    if (this.frozen()) return;
    const barcode = this.pendingGeneratedBarcode.get(this.rowKey(index));
    const row = this.lines.at(index);
    if (barcode && row) {
      row.controls.barcode.setValue(barcode);
      row.controls.barcode.markAsDirty();
      this.setRecord(this.barcodeGenerateErrors, index, '');
    }
    this.pendingGeneratedBarcode.delete(this.rowKey(index));
    this.setRecord(this.barcodeReplaceConfirmVisible, index, false);
  }

  protected cancelBarcodeReplace(index: number): void {
    this.pendingGeneratedBarcode.delete(this.rowKey(index));
    this.setRecord(this.barcodeReplaceConfirmVisible, index, false);
  }

  protected generateBatchNumber(index: number): void {
    if (this.frozen()) return;
    const row = this.lines.at(index);
    row.controls.batchNumber.setValue(this.batchDefaults.generateBatchNumber());
    row.controls.batchNumber.markAsDirty();
  }

  protected lookupTaxForLine(index: number): void {
    void this.applyTaxDefault(index, { respectDirty: false });
  }

  protected isTaxLookupLoading(index: number): boolean {
    return this.taxLookupLoading()[this.rowKey(index)] ?? false;
  }

  private createLineGroup(line?: PurchaseOrderLine) {
    const remaining = line ? (line.remainingQuantity ?? line.expectedQuantity) : 1;
    const percentage = Validators.compose(InputValidators.percentage());
    return this.fb.nonNullable.group(
      {
        clientLineId: [crypto.randomUUID() as string],
        purchaseOrderLineId: [line?.lineId ?? '', InputValidators.requiredText()],
        barcode: [line ? this.barcodeForLine(line) : '', InputValidators.requiredText(120)],
        batchNumber: [this.batchDefaults.generateBatchNumber(), InputValidators.requiredText(80)],
        quantity: [remaining, InputValidators.positiveNumber()],
        totalPurchaseCost: [(line?.unitCost ?? 0) * remaining, InputValidators.nonNegativeNumber()],
        mrp: [0, InputValidators.nonNegativeNumber()],
        salesPrice: [0, InputValidators.nonNegativeNumber()],
        taxRatePercent: [0, (control: AbstractControl) => this.noGst() ? null : percentage?.(control) ?? null],
        taxIncluded: [false],
        purchaseTaxIncluded: [false],
        expiryDate: [null as Date | string | null],
        manufacturingDate: [null as Date | string | null],
      },
      {
        validators: InputValidators.fieldLessThanOrEqual(
          'salesPrice',
          'mrp',
          'salesPriceExceedsMrp',
        ),
      },
    );
  }

  private async lookupInitialTaxDefaults(generation: number): Promise<void> {
    const profile = this.gstContext.salesHsnLookupContext();
    const resolved = profile === undefined
      ? await firstValueFrom(this.salesHsnProfile$, { defaultValue: null })
      : profile;
    if (!resolved || generation !== this.generation || !this.current()) return;

    this.lines.controls.forEach((_, index) => void this.applyTaxDefault(index));
  }

  // eslint-disable-next-line complexity -- Late tax lookups must respect edits and the current dialog generation.
  private async applyTaxDefault(
    index: number,
    options: { readonly respectDirty?: boolean } = {},
  ): Promise<void> {
    const profile = this.gstContext.salesHsnLookupContext();
    if (!profile) return;
    const respectDirty = options.respectDirty ?? true;
    const row = this.lines.at(index);
    if (
      !row ||
      this.status() !== 'editing' ||
      (respectDirty && row.controls.taxRatePercent.dirty)
    ) {
      return;
    }

    const line = this.findLine(row.controls.purchaseOrderLineId.value);
    const productName = line?.description.trim() ?? '';
    if (productName.length < 3) {
      return;
    }

    const original = row.getRawValue();
    const generation = this.generation;
    this.setTaxLookupLoading(index, true);
    try {
      const result = await this.batchDefaults.lookupHsn(productName);
      if (
        profile !== this.gstContext.salesHsnLookupContext() ||
        this.status() !== 'editing' ||
        this.loading() ||
        generation !== this.generation ||
        !this.lines.controls.includes(row) ||
        JSON.stringify(row.getRawValue()) !== JSON.stringify(original) ||
        (respectDirty && row.controls.taxRatePercent.dirty)
      )
        return;
      index = this.lines.controls.indexOf(row);
      const taxRatePercent = this.batchDefaults.getAutoTaxRatePercent(result);
      if (taxRatePercent !== null) {
        row.controls.taxRatePercent.setValue(taxRatePercent);
        if (!respectDirty) {
          row.controls.taxRatePercent.markAsDirty();
        }
      }
    } catch {
      // Keep manual tax entry available when lookup fails.
    } finally {
      const live = this.lines.controls.indexOf(row);
      if (live >= 0) this.setTaxLookupLoading(live, false);
    }
  }

  private setTaxLookupLoading(index: number, loading: boolean): void {
    this.setRecord(this.taxLookupLoading, index, loading || undefined);
  }

  private findLine(lineId: string): PurchaseOrderLine | undefined {
    return this.receivableLines.find((line) => line.lineId === lineId);
  }

  private barcodeForLine(line: PurchaseOrderLine): string {
    return (
      this.catalogSync.catalogEntries().find((entry) => entry.itemId === line.itemId)?.barcode ?? ''
    );
  }

  private rowKey(index: number): string {
    return this.lines.at(index)?.controls.clientLineId.value ?? '';
  }

  private setRecord<T>(
    target: { (): Record<string, T>; set(value: Record<string, T>): void },
    index: number,
    value: T | undefined,
  ): void {
    const key = this.rowKey(index);
    const current = { ...target() };
    if (value === undefined || value === '' || value === false) {
      delete current[key];
    } else {
      current[key] = value;
    }
    target.set(current);
  }

  protected async hide(): Promise<void> {
    if (!this.visible || !this.canClose()) return;
    const generation = this.generation;
    const saving = this.flush();
    this.closing = true;
    const saved = await saving;
    if (generation !== this.generation) return;
    this.closing = false;
    if (!saved || !this.canClose()) return;
    // A restored, exact tombstone may be cleaned using its captured identity. An in-flight
    // cleanup has not established that proof yet and must not gain authority from this close.
    const owner = this.owner;
    const poId = this.initializedPo;
    const confirmedOperationId = this.record?.confirmedOperationId;
    this.close();
    if (owner && confirmedOperationId) {
      try {
        await this.drafts.clearConfirmed(owner, poId, confirmedOperationId);
      } catch {
        /* The tombstone remains safe. */
      }
    }
  }
  private close(): void {
    this.generation++;
    this.valueChanges?.unsubscribe();
    this.unregisterLeave?.();
    this.unregisterDetach?.();
    this.correlation = null;
    this.owner = null;
    this.record = null;
    this.initializedPo = '';
    this.closing = false;
    this.visible = false;
    this.lines.clear({ emitEvent: false });
    this.form.reset({ referenceNumber: '', notes: '' }, { emitEvent: false });
    this.visibleChange.emit(false);
    this.closed.emit();
  }
  // eslint-disable-next-line complexity -- Keep draft persistence and recovery checks in submission order.
  protected async submit(): Promise<void> {
    if (
      this.frozen() ||
      this.form.invalid ||
      this.remainingError() ||
      this.duplicateLotError() ||
      !this.lines.length ||
      !this.owner ||
      !this.current()
    )
      return;
    const candidate = this.editable();
    const policyGeneration = this.generation;
    await this.access.refresh();
    if (this.frozen() || policyGeneration !== this.generation || !this.current() ||
        JSON.stringify(candidate) !== JSON.stringify(this.editable())) return;
    for (const line of candidate.lines) {
      if (line.expiryDate && line.manufacturingDate && line.manufacturingDate > line.expiryDate) {
        this.errorMessage.set('expiry.dateOrder');
        return;
      }
      const orderLine = this.order.lines.find((x) => x.lineId === line.purchaseOrderLineId);
      try {
        const policy = await firstValueFrom(
          this.expiryPolicies.read(orderLine?.itemId ?? undefined),
        );
        if (
          policyGeneration !== this.generation ||
          !this.current() ||
          JSON.stringify(candidate) !== JSON.stringify(this.editable())
        )
          return;
        if (policy.effectivePolicy.expiryRequired && !line.expiryDate) {
          this.errorMessage.set('expiry.receiptRequired');
          return;
        }
      } catch {
        this.errorMessage.set('expiry.loadFailed');
        return;
      }
    }
    this.loading.set(true);
    this.form.disable({ emitEvent: false });
    const generation = this.generation;
    await this.saveQueue;
    if (generation !== this.generation || !this.current()) return;
    if (this.saveFailed || this.access.blockingMessage() || !this.canReceiveNew()) {
      this.loading.set(false);
      this.form.enable({ emitEvent: false });
      return;
    }
    await this.prepareReceipt(this.owner, this.initializedPo, generation);
  }

  private async prepareReceipt(owner: ShopScope, poId: string, generation: number): Promise<void> {
    try {
      const draft = this.editable();
      const record = await this.drafts.prepare(
        owner,
        poId,
        this.noGst()
          ? { ...draft, lines: draft.lines.map(line => ({ ...line, taxRatePercent: 0, taxIncluded: false })) }
          : draft,
        this.record?.revision ?? 0,
      );
      if (!this.isCurrentDialog(generation) || this.access.blockingMessage() || !this.canReceiveNew()) {
        await this.abandonPreparation(owner, poId, generation, record);
        return;
      }
      this.adoptPreparedRecord(owner, poId, record);
      if (!record.pending || !this.correlation) return;
      this.status.set('sending');
      this.rowErrors.set([]);
      this.errorMessage.set('');
      this.localizedError.set(undefined);
      this.receive.emit({
        correlation: this.correlation,
        payload: record.pending.payload,
        recovery: record.pending.status === 'unknown',
      });
    } catch {
      if (this.isCurrentDialog(generation)) {
        this.errorMessage.set('purchaseOrders.receiving.storageError');
        if (this.canReceiveNew()) this.form.enable({ emitEvent: false });
      }
    } finally {
      if (generation === this.generation) this.loading.set(false);
    }
  }

  private isCurrentDialog(generation: number): boolean {
    return generation === this.generation && this.current();
  }

  private async abandonPreparation(
    owner: ShopScope,
    poId: string,
    generation: number,
    prepared: ReceivingDraftRecord,
  ): Promise<void> {
    let record: ReceivingDraftRecord | null = prepared;
    let releaseFailed = false;
    const pending = prepared.pending;
    if (pending?.status === 'sending') {
      try {
        record = await this.drafts.releaseUnsent(owner, poId, pending.operationId, prepared.revision);
      } catch {
        releaseFailed = true;
      }
    }
    if (!this.isCurrentDialog(generation)) return;
    this.adoptPreparedRecord(owner, poId, record);
    if (releaseFailed) this.errorMessage.set('purchaseOrders.receiving.storageError');
  }

  private adoptPreparedRecord(
    owner: ShopScope,
    poId: string,
    record: ReceivingDraftRecord | null,
  ): void {
    this.record = record;
    this.revisions.set(JSON.stringify([owner.userId, owner.shopId, poId]), record?.revision ?? 0);
    this.correlation = record?.pending
      ? { scope: owner, purchaseOrderId: poId, operationId: record.pending.operationId }
      : null;
    this.handlingResult = '';
    if (record) this.restore(record.draft);
    else this.recoveryOnly.set(true);
    this.status.set(record?.confirmedOperationId ? 'confirmed' : record?.pending ? 'unknown' : 'editing');
    if (this.status() === 'editing' && !this.recoveryOnly() && this.canReceiveNew())
      this.form.enable({ emitEvent: false });
    else this.form.disable({ emitEvent: false });
  }

  protected lookForSavedReceipt(): void {
    if (this.recoveryOnly() && !this.busy() && this.current()) void this.initialize();
  }

  protected retryReceipt(): void {
    if (this.busy() || !this.record?.pending || !this.correlation || !this.current()) return;
    this.status.set('sending');
    this.handlingResult = '';
    this.receive.emit({
      correlation: this.correlation,
      payload: this.record.pending.payload,
      recovery: true,
    });
  }
  protected checkReceipt(): void {
    if (this.busy() || !this.correlation || !this.current()) return;
    this.loading.set(true);
    this.handlingResult = '';
    this.facade.checkReceipt(this.correlation);
  }
}
