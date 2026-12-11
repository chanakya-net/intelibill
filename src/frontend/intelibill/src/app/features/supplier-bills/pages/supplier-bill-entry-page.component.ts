import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import type { SupplierBillQuery, SupplierBillWriteResult, UnbilledReceiptLot, UnbilledReceiptLotQuery } from '@intelibill/api';
import { IbButtonDirective, IbCardComponent, IbErrorBannerComponent, IbPageHeaderComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucidePlus } from '@lucide/angular';

import { Gstr2bBookingHandoff, type Gstr2bBookingPrefill } from '../../../core/services/gstr2b-booking-handoff.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { SupplierBillFieldsComponent } from '../components/supplier-bill-fields.component';
import { SupplierBillLineComponent } from '../components/supplier-bill-line.component';
import { SupplierBillRecoveryComponent } from '../components/supplier-bill-recovery.component';
import { SupplierBillTaxSummaryComponent } from '../components/supplier-bill-tax-summary.component';
import { UnbilledLotsPickerComponent } from '../components/unbilled-lots-picker.component';
import {
  SUPPLIER_BILL_LINE_LIMIT, addReceiptLots, billPreviewRequest, newBillEntry, newBillEntryLine, supportsLinkedLots,
  type BillEntry, type BillEntryHeader, type BillEntryLine,
} from '../services/supplier-bill-entry';
import { SupplierBillWriteSession } from '../services/supplier-bill-write.service';
import { SupplierBillFacade } from '../state/supplier-bill.facade';

@Component({
  selector: 'app-supplier-bill-entry-page',
  imports: [
    FormsModule, RouterLink, TranslocoPipe, IbButtonDirective, IbCardComponent, IbErrorBannerComponent, IbPageHeaderComponent,
    LucideArrowLeft, LucidePlus, PageSkeletonComponent, SupplierBillFieldsComponent, SupplierBillLineComponent,
    SupplierBillTaxSummaryComponent, UnbilledLotsPickerComponent, SupplierBillRecoveryComponent,
  ],
  providers: [SupplierBillWriteSession],
  templateUrl: './supplier-bill-entry-page.component.html',
  styleUrl: './supplier-bill-entry-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierBillEntryPageComponent {
  private readonly context = inject(ShopContextService);
  private readonly route = inject(ActivatedRoute);
  private readonly gstr2b = inject(Gstr2bBookingHandoff);
  private readonly router = inject(Router);
  private readonly gstContext = inject(ShopGstCatalogueContextService);
  private readonly permissions = inject(ShopPermissionsService);
  protected readonly canReturnToGstr2b = computed(() => {
    const capability = this.gstContext.capability();
    return this.permissions.isOwnerOrManagerOfActiveShop() && capability.status === 'ready' && capability.allowed;
  });
  protected readonly facade = inject(SupplierBillFacade);
  protected readonly writes = inject(SupplierBillWriteSession);
  private readonly params = toSignal(this.route.queryParamMap);
  protected readonly gstr2bPrefill = computed(() => {
    const prefill = this.gstr2b.prefill();
    return prefill && prefill.caseId === this.params()?.get('gstr2bCase') ? prefill : null;
  });
  private readonly edited = signal<{ readonly view: string; readonly entry: BillEntry } | null>(null);
  private readonly pickerView = signal('');
  private readonly expandedLotFilter = signal('');
  private readonly view = computed(() => {
    const scope = this.context.scope();
    const params = this.params();
    return JSON.stringify([
      scope?.epoch, params?.get('supplierId'), params?.get('lotIds'),
      params?.get('purchaseOrderId'), params?.get('purchaseOrderReceiptId'), params?.get('gstr2bCase'),
    ]);
  });
  private readonly routeSupplierId = computed(() => this.params()?.get('supplierId') ?? this.gstr2bPrefill()?.supplierId ?? '');
  private readonly routeLotIds = computed(() => [
    ...new Set((this.params()?.get('lotIds') ?? '').split(',').map((id) => id.trim().toLowerCase()).filter(Boolean)),
  ]);
  private readonly receiptSource = computed(() => ({
    purchaseOrderId: this.params()?.get('purchaseOrderId') || undefined,
    purchaseOrderReceiptId: this.params()?.get('purchaseOrderReceiptId') || undefined,
  }));
  private readonly supplierId = computed(() => {
    const edit = this.edited();
    return edit?.view === this.view() ? edit.entry.supplierId : this.routeSupplierId();
  });
  private readonly seedQuery = computed<UnbilledReceiptLotQuery | null>(() => {
    const supplierId = this.routeSupplierId();
    const ids = this.routeLotIds();
    return supplierId && ids.length ? { supplierId, ...this.receiptSource(), receiptValueIds: ids.join(',') } : null;
  });
  private readonly seed = computed(() => {
    const state = this.facade.seedLots();
    return this.seedQuery() && state.query === this.seedQuery() ? state : null;
  });
  protected readonly seedError = computed(() => this.edited()?.view !== this.view() ? this.seed()?.errorKey ?? '' : '');
  private readonly seedPending = computed(() => !!this.seedQuery() && this.edited()?.view !== this.view()
    && (!this.seed() || this.seed()?.busy === true));
  protected readonly entry = computed(() => {
    const edit = this.edited();
    if (edit?.view === this.view()) return edit.entry;

    const entry = newBillEntry(this.supplierId());
    const prefill = this.gstr2bPrefill();
    if (prefill) return applyGstr2bPrefill(entry, prefill);
    return addReceiptLots(entry, this.seed()?.value?.items ?? []);
  });
  protected readonly sourceMissing = computed(() => {
    const seeded = this.seed()?.value;
    return this.edited()?.view !== this.view() && !!seeded && seeded.items.length !== this.routeLotIds().length;
  });

  protected readonly suppliers = computed(() => this.facade.suppliers().value ?? []);
  protected readonly invoiceQuery = computed<SupplierBillQuery | null>(() => {
    const { supplierId, documentType } = this.entry();
    return supplierId && documentType !== 'Invoice' ? { supplierId, documentType: 'Invoice', status: 'Recorded' } : null;
  }, { equal: (left, right) => left?.supplierId === right?.supplierId });
  protected readonly invoices = computed(() => {
    const state = this.facade.invoices();
    return state.query?.supplierId === this.supplierId() ? state.value?.items ?? [] : [];
  });
  private readonly filterView = computed(() => `${this.view()}:${this.supplierId()}`);
  private readonly pickerQuery = computed<UnbilledReceiptLotQuery | null>(() => {
    const supplierId = this.supplierId();
    if (!supplierId) return null;
    const filters = supplierId === this.routeSupplierId() && this.expandedLotFilter() !== this.filterView()
      ? this.receiptSource() : {};
    return { supplierId, ...filters, pageSize: 50 };
  });
  protected readonly pickerLots = computed(() => {
    const state = this.facade.lots();
    return sameLotFilter(state.query, this.pickerQuery()) ? state : null;
  });
  protected readonly filteredLots = computed(() => {
    const query = this.pickerQuery();
    return !!(query?.purchaseOrderId || query?.purchaseOrderReceiptId);
  });
  protected readonly availableLots = computed(() => {
    const linked = new Set(this.entry().lines.map((line) => line.receiptValueId));
    return (this.pickerLots()?.value?.items ?? []).filter((lot) => !linked.has(lot.receiptValueId));
  });
  protected readonly remains = computed(() => SUPPLIER_BILL_LINE_LIMIT - this.entry().lines.length);
  protected readonly pickerOpen = computed(() => {
    const requested = this.pickerView();
    const view = this.view();
    return this.canPick() && (requested === view ||
      (requested !== `closed:${view}` && this.params()?.get('pickLots') === '1'));
  });
  protected readonly pending = computed(() => this.writes.pending()?.pending ?? null);
  protected readonly blocked = computed(() => this.writes.busy() || !!this.pending() || this.seedPending());
  protected readonly lotsCompatible = computed(() => supportsLinkedLots(this.entry()));
  protected readonly canPick = computed(() => this.entry().documentType === 'Invoice' && !this.blocked()
    && !!this.supplierId() && this.remains() > 0);
  protected readonly request = computed(() => billPreviewRequest(this.entry()), { equal: sameRequest });
  protected readonly preview = computed(() => {
    const state = this.facade.preview();
    return this.request() && state.query === this.request() ? state : null;
  });
  protected readonly canRecord = computed(() =>
    this.writes.ready() && !this.blocked() && this.preview()?.value?.totalMatchesEntered === true,
  );

  constructor() {
    effect(() => {
      const scope = this.context.scope();
      if (!scope?.shopId) return;
      untracked(() => {
        this.loadSuppliers();
        void this.writes.open(scope, null);
      });
    });
    effect(() => {
      const query = this.seedQuery();
      if (this.context.scope()?.shopId) untracked(() => this.facade.load({ kind: 'seedLots', query }));
    });
    effect(() => {
      const query = this.pickerQuery();
      const open = this.pickerOpen();
      if (open && this.context.scope()?.shopId) {
        untracked(() => {
          if (!this.pickerLots()) this.facade.load({ kind: 'lots', query });
        });
      }
    });
    effect(() => {
      const query = this.invoiceQuery();
      if (query && this.context.scope()?.shopId) untracked(() => this.facade.load({ kind: 'invoices', query }));
    });
    effect(() => {
      const query = this.request();
      if (this.context.scope()?.shopId) untracked(() => this.facade.load({ kind: 'preview', query }));
    });
  }

  protected loadSuppliers(): void {
    this.facade.load({ kind: 'suppliers', query: null });
  }

  protected reloadSeed(): void {
    this.facade.load({ kind: 'seedLots', query: this.seedQuery() });
  }

  protected reloadLots(): void {
    this.facade.load({ kind: 'lots', query: this.pickerLots()?.query ?? this.pickerQuery() });
  }

  protected moreLots(): void {
    const query = this.pickerQuery();
    const cursor = this.pickerLots()?.value?.nextCursor;
    if (query && cursor) this.facade.load({ kind: 'lots', query: { ...query, cursor } });
  }

  protected showAllLots(): void {
    this.expandedLotFilter.set(this.filterView());
  }

  protected reloadInvoices(): void {
    const query = this.facade.invoices().query ?? this.invoiceQuery();
    if (query) this.facade.load({ kind: 'invoices', query });
  }

  protected moreInvoices(): void {
    const query = this.invoiceQuery();
    const cursor = this.facade.invoices().value?.nextCursor;
    if (query && cursor) this.facade.load({ kind: 'invoices', query: { ...query, cursor } });
  }

  protected changeHeader(patch: Partial<BillEntryHeader>): void {
    const entry = this.entry();
    const updated = { ...entry, ...patch };
    if (patch.supplierId !== undefined && patch.supplierId !== entry.supplierId) {
      this.update({ ...updated, originalBillId: null, lines: entry.lines.filter((line) => !line.receiptValueId) });
      return;
    }
    this.update(updated);
  }

  protected addLine(): void {
    if (this.remains() <= 0) return;
    const entry = this.entry();
    this.update({ ...entry, lines: [...entry.lines, newBillEntryLine()] });
  }

  protected changeLine(key: string, patch: Partial<BillEntryLine>): void {
    const entry = this.entry();
    this.update({ ...entry, lines: entry.lines.map((line) => line.key === key ? { ...line, ...patch } : line) });
  }

  protected removeLine(key: string): void {
    const entry = this.entry();
    this.update({ ...entry, lines: entry.lines.filter((line) => line.key !== key) });
  }

  protected addLots(lots: readonly UnbilledReceiptLot[]): void {
    this.update(addReceiptLots(this.entry(), lots));
    this.closePicker();
  }

  protected openPicker(): void {
    this.pickerView.set(this.view());
  }

  protected closePicker(): void {
    this.pickerView.set(`closed:${this.view()}`);
  }

  protected async record(): Promise<void> {
    const request = this.request();
    const prefill = this.gstr2bPrefill();
    if (this.canRecord() && request) await this.openResult(await this.writes.record(request), prefill);
  }

  protected async recover(action: 'check' | 'retry'): Promise<void> {
    const prefill = this.gstr2bPrefill();
    const pending = this.writes.pending()?.pending?.payload.payload;
    const matches = prefill && pending?.kind === 'record'
      && pending.request.supplierDocumentNumber === prefill.supplierDocumentNumber
      && pending.request.supplierDocumentDate === prefill.supplierDocumentDate
      && (!prefill.supplierId || pending.request.supplierId === prefill.supplierId);
    await this.openResult(await this.writes.recover(action), matches ? prefill : null);
  }

  private update(entry: BillEntry): void {
    this.edited.set({ view: this.view(), entry });
  }

  private async openResult(result: SupplierBillWriteResult | null, prefill: Gstr2bBookingPrefill | null): Promise<void> {
    if (!result) return;
    if (prefill && this.gstr2b.finish(prefill, result.id) && this.canReturnToGstr2b()) {
      await this.router.navigate(['/reports/gst/gstr2b'], { queryParams: { period: prefill.period, case: prefill.caseId } });
      return;
    }
    await this.router.navigate(['/supplier-bills', result.id]);
  }
}

function applyGstr2bPrefill(entry: BillEntry, prefill: Gstr2bBookingPrefill): BillEntry {
  const {
    supplierDocumentNumber,
    supplierDocumentDate,
    bookingDate,
    documentType,
    placeOfSupplyStateCode,
    reverseCharge,
    documentTotal,
  } = prefill;
  return { ...entry, supplierDocumentNumber, supplierDocumentDate, bookingDate, documentType, placeOfSupplyStateCode,
    reverseCharge, documentTotal };
}

function sameRequest(left: unknown, right: unknown): boolean {
  return JSON.stringify(left) === JSON.stringify(right);
}

function sameLotFilter(left: UnbilledReceiptLotQuery | null, right: UnbilledReceiptLotQuery | null): boolean {
  return !!left && !!right && left.supplierId === right.supplierId
    && left.purchaseOrderId === right.purchaseOrderId && left.purchaseOrderReceiptId === right.purchaseOrderReceiptId;
}
