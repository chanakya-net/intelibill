import { localizedErrorSignal } from '../../../core/i18n/localized-error-signal';
import { CommonModule } from '@angular/common';
import {
  type OnDestroy,
  type OnInit,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  EventEmitter,
  Injector,
  Input,
  Output,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { IbButtonDirective, IbDialogComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideSave, LucideSend, LucideTrash } from '@lucide/angular';
import type { Subscription } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import { supplierOptionLabel } from '../../../shared/models/party-directory.models';
import { RemotePartySearch } from '../../../shared/models/remote-party-search';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import { handleComboboxKeydown } from '../../../shared/utils/combobox-navigation.util';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { type Supplier, SupplierService } from '../../suppliers/services/supplier.service';
import { PurchaseOrderLineFormComponent } from '../components/purchase-order-line-form.component';
import { PurchaseOrderLinesTableComponent } from '../components/purchase-order-lines-table.component';
import { PurchaseOrderDraftStateService } from '../services/purchase-order-draft-state.service';
import type { CreatePurchaseOrderLineRequest } from '../services/purchase-order.service';
import { PurchaseOrdersFacade } from '../state/purchase-orders.facade';

@Component({
  selector: 'app-purchase-order-builder-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    ReactiveFormsModule,
    TranslocoPipe,
    IbButtonDirective,
    IbDialogComponent,
    LucideSave,
    LucideSend,
    LucideTrash,
    DefinitionAccessNoticeComponent,
    PurchaseOrderLineFormComponent,
    PurchaseOrderLinesTableComponent,
  ],
  templateUrl: './purchase-order-builder-page.component.html',
  styleUrl: './purchase-order-builder-page.component.scss',
})
export class PurchaseOrderBuilderPageComponent implements OnInit, OnDestroy {
  private readonly authService = inject(AuthService);
  private readonly fb = inject(FormBuilder);
  private readonly router = inject(Router);
  private readonly partyInjector = inject(Injector);
  private readonly partyContext = inject(ShopContextService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly permissions = inject(ShopPermissionsService);
  protected readonly operatingAccess = inject(OperatingAccessHintService);
  protected readonly draftState = inject(PurchaseOrderDraftStateService);
  protected readonly facade = inject(PurchaseOrdersFacade);

  private readonly supplierSearch = new RemotePartySearch<Supplier>(
    (search) =>
      this.partyInjector.get(SupplierService).getDirectory({
        search,
        status: 'active',
        pageNumber: 1,
        pageSize: 20,
        includeSystem: false,
      }),
    () => this.partyContext.epoch(),
    (items) => this.supplierNameSuggestions.set(items.map(supplierOptionLabel)),
  );
  private readonly selectedSupplier = signal<Supplier | null>(null);
  private restoredSupplierId: string | null = null;
  private supplierInputRevision = 0;
  private restoreSubscription: Subscription | undefined;
  private autosaveTimer: ReturnType<typeof setTimeout> | null = null;
  private clearLocalDraftAfterCreate = false;
  private hasServerMutation = false;

  protected readonly supplierSearchLoading = this.supplierSearch.loading;
  protected readonly supplierSearchError = this.supplierSearch.error;
  protected readonly supplierSuggestions = this.supplierSearch.items;
  protected readonly supplierNameSuggestions = signal<string[]>([]);
  protected readonly supplierSuggestionsOpen = signal(false);
  protected readonly activeSupplierIndex = signal(-1);
  readonly localizedError =
    localizedErrorSignal(this.facade.localizedError);

  @Input() purchaseOrderId: string | null = null;
  @Output() readonly closeRequested = new EventEmitter<boolean>();

  readonly form = this.fb.group({
    supplierName: [''],
    orderDate: [null as Date | string | null],
    expectedDeliveryDate: [null as Date | string | null],
    supplierReferenceNumber: ['', InputValidators.optionalText(100)],
    notes: ['', InputValidators.optionalText(1000)],
  });

  constructor() {
    this.form.controls.supplierName.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        ++this.supplierInputRevision;
        this.restoreSubscription?.unsubscribe();
      });
    this.registerServerHydrationEffects();
    this.partyContext.changes$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.supplierSearch.destroy();
      this.supplierSearch.items.set([]);
      this.supplierNameSuggestions.set([]);
      this.selectedSupplier.set(null);
      this.restoreSubscription?.unsubscribe();
      this.restoredSupplierId = null;
    });
  }

  // eslint-disable-next-line @typescript-eslint/no-misused-promises -- Keep initialization awaitable for direct callers.
  async ngOnInit(): Promise<void> {
    if (!this.permissions.canManagePurchaseOrders()) {
      this.closeRequested.emit(false);
      return;
    }
    await this.draftState.loadDraft(this.activeShopId(), this.purchaseOrderId);
    this.patchHeaderForm();
    if (this.purchaseOrderId) {
      this.facade.loadDetail(this.purchaseOrderId);
    }
    this.form.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.scheduleAutosave());
  }

  ngOnDestroy(): void {
    this.supplierSearch.destroy();
    this.restoreSubscription?.unsubscribe();
    if (this.autosaveTimer) {
      clearTimeout(this.autosaveTimer);
    }
    this.facade.clearDetail();
  }

  fieldError(field: string) {
    return this.localizedError()?.fieldErrors.find((error) => error.field === field);
  }

  addLine(line: CreatePurchaseOrderLineRequest): void {
    void this.draftState.addOrMergeLine(this.activeShopId(), line);
  }

  removeLine(itemId: string): void {
    void this.draftState.removeLine(this.activeShopId(), itemId);
  }

  protected onSupplierSearch(event: { readonly query: string } | string): void {
    const query = typeof event === 'string' ? event : event.query;
    this.activeSupplierIndex.set(-1);
    this.supplierSearch.search(query);
  }

  protected onSupplierInput(event: Event): void {
    this.onSupplierSearch((event.target as HTMLInputElement).value);
    this.supplierSuggestionsOpen.set(true);
  }

  protected onSupplierFocus(): void {
    this.onSupplierSearch(this.form.controls.supplierName.value ?? '');
    this.supplierSuggestionsOpen.set(true);
  }

  protected onSupplierBlur(): void {
    this.supplierSuggestionsOpen.set(false);
    this.activeSupplierIndex.set(-1);
  }

  protected supplierOptionId(index: number): string {
    return `po-builder-supplier-option-${index}`;
  }

  protected activeSupplierOptionId(): string | null {
    const index = this.activeSupplierIndex();
    return this.supplierSuggestionsOpen() && index >= 0 && index < this.supplierNameSuggestions().length
      ? this.supplierOptionId(index)
      : null;
  }

  protected onSupplierKeydown(event: KeyboardEvent): void {
    handleComboboxKeydown(event, {
      items: this.supplierNameSuggestions(),
      isOpen: this.supplierSuggestionsOpen(),
      activeIndex: this.activeSupplierIndex(),
      optionId: (index) => this.supplierOptionId(index),
      setOpen: (open) => this.supplierSuggestionsOpen.set(open),
      setActiveIndex: (index) => this.activeSupplierIndex.set(index),
      onSelect: (label) => this.onSupplierSelected(label),
    });
  }

  protected onSupplierSelected(label: string): void {
    const supplier = this.resolveSupplier(label);
    this.supplierSuggestionsOpen.set(false);
    this.activeSupplierIndex.set(-1);
    if (supplier) {
      this.restoreSubscription?.unsubscribe();
      this.restoredSupplierId = supplier.id;
      this.form.controls.supplierName.setValue(supplier.name);
    }
  }

  requestClose(): void {
    this.closeRequested.emit(this.hasServerMutation);
  }

  saveDraft(): void {
    if (!this.permissions.canManagePurchaseOrders() || this.operatingAccess.blockingMessage()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const payload = this.draftState.toPayload();
    if (this.purchaseOrderId) {
      this.hasServerMutation = true;
      this.facade.updateDraft(this.purchaseOrderId, payload);
    } else {
      this.clearLocalDraftAfterCreate = true;
      this.facade.createDraft(payload);
    }
  }

  placeOrder(): void {
    if (
      !this.purchaseOrderId ||
      !this.permissions.canManagePurchaseOrders() ||
      this.operatingAccess.blockingMessage()
    ) {
      return;
    }
    this.hasServerMutation = true;
    this.facade.placeOrder(this.purchaseOrderId);
  }

  async discardDraft(): Promise<void> {
    await this.draftState.clearDraft(this.activeShopId());
    this.closeRequested.emit(this.hasServerMutation);
  }

  private registerServerHydrationEffects(): void {
    effect(() => {
      const order = this.facade.selectedOrder();
      if (!order || this.purchaseOrderId !== order.purchaseOrderId) {
        return;
      }
      if (order.status !== 'Draft') {
        this.closeRequested.emit(true);
        return;
      }
      if (
        this.draftState.hasRestoredLocalDraft() &&
        this.draftState.restoredPurchaseOrderId() === order.purchaseOrderId
      ) {
        untracked(() => this.patchHeaderForm());
        return;
      }
      this.draftState.replaceFromServer(order);
      untracked(() => this.patchHeaderForm());
    });
    effect(() => {
      const supplierId = this.draftState.header().supplier?.id;
      if (!supplierId || supplierId === this.restoredSupplierId) {
        return;
      }
      this.restoredSupplierId = supplierId;
      this.restoreSubscription?.unsubscribe();
      const epoch = this.partyContext.epoch();
      const inputRevision = this.supplierInputRevision;
      this.restoreSubscription = this.partyInjector
        .get(SupplierService)
        .getSupplier(supplierId)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (supplier) => {
            if (
              epoch !== this.partyContext.epoch() ||
              inputRevision !== this.supplierInputRevision ||
              this.draftState.header().supplier?.id !== supplierId
            ) {
              return;
            }
            this.selectedSupplier.set(supplier);
            this.draftState.resolveSupplierName(supplier.supplierId, supplier.name);
            this.form.controls.supplierName.setValue(supplier.name, { emitEvent: false });
          },
          error: () => undefined,
        });
    });
    effect(() => {
      const order = this.facade.selectedOrder();
      if (!this.clearLocalDraftAfterCreate || !order || this.purchaseOrderId) {
        return;
      }
      this.clearLocalDraftAfterCreate = false;
      void this.draftState
        .clearDraft(this.activeShopId())
        .then(() => this.router.navigate(['/inventory/purchase-orders', order.purchaseOrderId]));
    });
    effect(() => {
      if (this.clearLocalDraftAfterCreate && this.facade.errorMessage()) {
        this.clearLocalDraftAfterCreate = false;
      }
    });
  }

  private scheduleAutosave(): void {
    if (this.autosaveTimer) {
      clearTimeout(this.autosaveTimer);
    }
    this.autosaveTimer = setTimeout(() => {
      const raw = this.form.getRawValue();
      const supplier = this.resolveSupplier(raw.supplierName ?? '');
      void this.draftState.updateHeader(this.activeShopId(), {
        purchaseOrderId: this.purchaseOrderId,
        supplier,
        orderDate: this.toIsoDateOrNull(raw.orderDate),
        expectedDeliveryDate: this.toIsoDateOrNull(raw.expectedDeliveryDate),
        supplierReferenceNumber: raw.supplierReferenceNumber || null,
        notes: raw.notes || null,
      });
    }, 250);
  }

  private patchHeaderForm(): void {
    const header = this.draftState.header();
    const supplierName =
      header.supplier?.name ||
      this.supplierSuggestions().find((s) => s.supplierId === header.supplier?.id)?.name ||
      '';
    this.form.patchValue(
      {
        supplierName,
        orderDate: header.orderDate ?? '',
        expectedDeliveryDate: header.expectedDeliveryDate ?? '',
        supplierReferenceNumber: header.supplierReferenceNumber ?? '',
        notes: header.notes ?? '',
      },
      { emitEvent: false },
    );
  }

  private toIsoDateOrNull(value: Date | string | null | undefined): string | null {
    if (!value) {
      return null;
    }
    return typeof value === 'string' ? value.trim() || null : formatLocalIsoDate(value);
  }

  private resolveSupplier(name: string): { readonly id: string; readonly name: string } | null {
    const selected = this.selectedSupplier();
    if (selected && (name === selected.name || name === supplierOptionLabel(selected))) {
      return { id: selected.supplierId, name: selected.name };
    }
    const supplier = this.supplierSuggestions().find((c) => supplierOptionLabel(c) === name);
    if (supplier) {
      this.selectedSupplier.set(supplier);
      return { id: supplier.supplierId, name: supplier.name };
    }
    const current = this.draftState.header().supplier;
    if (
      current &&
      (name === current.name ||
        (!name && !current.name) ||
        (selected?.supplierId === current.id && name === supplierOptionLabel(selected)))
    ) {
      return current;
    }
    return null;
  }

  private activeShopId(): string {
    return this.authService.session()?.activeShopId ?? '';
  }
}
