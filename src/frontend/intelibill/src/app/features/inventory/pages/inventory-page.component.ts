import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { Store } from '@ngrx/store';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbCardComponent,
  IbConfirmService,
  IbErrorBannerComponent,
  IbKbdComponent,
  type IbKpiItem,
  IbKpiStripComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
} from '@intelibill/ui';
import { LucidePlus, LucidePrinter, LucideRefreshCw } from '@lucide/angular';

import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { AuthService } from '../../../core/auth/auth.service';
import type { RootState } from '../../../core/state/app.state';
import { AddProductOverlayComponent } from '../components/add-product-overlay.component';
import { type BarcodeLabelPrintCandidate, BarcodeLabelPrintDialogComponent } from '../components/barcode-label-print-dialog.component';
import { EditItemOverlayComponent } from '../components/edit-item-overlay.component';
import { InventoryFilterBarComponent } from '../components/inventory-filter-bar.component';
import { InventoryTableComponent } from '../components/inventory-table.component';
import { GstGapChipsComponent } from '../../../shared/gst/gst-gap-chips.component';
import { type GstCatalogueGap, parseGstCatalogueGap } from '../../../shared/gst/gst-supply-class';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import type {
  BarcodeLabelPrintRequest,
  Item,
  ItemCatalogStatusFilter,
} from '../services/inventory.models';
import { InventoryService } from '../services/inventory.service';
import { BlobDownloadService } from '../../../shared/utils/blob-download.service';
import { InventoryActions } from '../state/inventory.actions';
import {
  selectInventoryErrorMessage,
  selectInventoryGstGaps,
  selectInventoryItems,
  selectInventoryLastAddedItem,
  selectInventoryLastMutationSucceeded,
  selectInventoryLastMutationType,
  selectInventoryLoadErrorMessage,
  selectInventoryLoadingItems,
  selectInventoryPagination,
  selectInventorySubmitting,
  selectInventorySummary,
} from '../state/inventory.selectors';

const rupeeFormatter = new Intl.NumberFormat('en-IN', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

@Component({
  selector: 'app-inventory-page',
  standalone: true,
  imports: [
    DefinitionAccessNoticeComponent,
    IbButtonDirective,
    IbCardComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbKpiStripComponent,
    IbPageHeaderComponent,
    LucidePlus,
    LucidePrinter,
    LucideRefreshCw,
    AddProductOverlayComponent,
    BarcodeLabelPrintDialogComponent,
    EditItemOverlayComponent,
    GstGapChipsComponent,
    InventoryFilterBarComponent,
    InventoryTableComponent,
    TranslocoPipe,
  ],
  templateUrl: './inventory-page.component.html',
  styleUrl: './inventory-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InventoryPageComponent {
  readonly definitionAccess = inject(OperatingAccessHintService);
  readonly gstContext = inject(ShopGstCatalogueContextService);
  private readonly store = inject(Store<RootState>);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router, { optional: true });
  private readonly authService = inject(AuthService);
  private readonly inventoryService = inject(InventoryService);
  private readonly confirmService = inject(IbConfirmService);
  private readonly blobDownloadService = inject(BlobDownloadService);
  private readonly translocoService = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);

  readonly filterBar = viewChild(InventoryFilterBarComponent);

  readonly items = this.store.selectSignal(selectInventoryItems);
  readonly gstGaps = this.store.selectSignal(selectInventoryGstGaps);
  readonly searchValue = signal('');
  readonly statusFilter = signal<ItemCatalogStatusFilter>('all');
  readonly gstGapFilter = signal<GstCatalogueGap | null>(
    parseGstCatalogueGap(this.route?.snapshot.queryParamMap.get('gstGap')),
  );
  readonly pageNumber = signal(1);
  readonly pageSize = signal(20);

  readonly pagination = this.store.selectSignal(selectInventoryPagination);
  readonly summary = this.store.selectSignal(selectInventorySummary);

  readonly footerStart = computed(() => {
    const total = this.pagination().totalCount;
    if (total === 0) {
      return 0;
    }
    return (this.pageNumber() - 1) * this.pageSize() + 1;
  });

  readonly footerEnd = computed(() => {
    const total = this.pagination().totalCount;
    const end = this.pageNumber() * this.pageSize();
    return end > total ? total : end;
  });

  readonly isLoadingItems = this.store.selectSignal(selectInventoryLoadingItems);
  readonly isSubmitting = this.store.selectSignal(selectInventorySubmitting);
  readonly serverError = this.store.selectSignal(selectInventoryErrorMessage);
  readonly loadError = this.store.selectSignal(selectInventoryLoadErrorMessage);
  readonly lastMutationType = this.store.selectSignal(selectInventoryLastMutationType);
  readonly lastMutationSucceeded = this.store.selectSignal(selectInventoryLastMutationSucceeded);
  readonly lastAddedItem = this.store.selectSignal(selectInventoryLastAddedItem);

  readonly session = this.authService.session;
  readonly activeShopRole = computed(() => {
    const session = this.session();
    if (!session) {
      return '';
    }
    const activeShop =
      session.shops.find((shop) => shop.shopId === session.activeShopId) ??
      session.shops.find((shop) => shop.isDefault);
    return activeShop?.role ?? '';
  });

  readonly canManageInventory = computed(() => {
    const role = this.activeShopRole().toLowerCase();
    return role === 'owner' || role === 'manager';
  });

  readonly kpiItems = computed<readonly IbKpiItem[]>(() => {
    const s = this.summary();
    const currency = this.translocoService.translate('common.currencySymbol');
    const lowCount = s?.runningLowStockCount ?? 0;
    const outCount = s?.criticalStockCount ?? 0;
    return [
      {
        id: 'active',
        label: this.translocoService.translate('inventory.activeProducts'),
        value: `${s?.activeItems ?? 0} / ${s?.totalItems ?? 0}`,
        tone: 'primary',
      },
      {
        id: 'value',
        label: this.translocoService.translate('inventory.currentStockValue'),
        value: `${currency}${rupeeFormatter.format(s?.totalStockValueAtSalesPrice ?? 0)}`,
        tone: 'success',
      },
      {
        id: 'low',
        label: this.translocoService.translate('inventory.lowStock'),
        value: String(lowCount),
        tone: lowCount > 0 ? 'warn' : 'neutral',
      },
      {
        id: 'out',
        label: this.translocoService.translate('inventory.outOfStock'),
        value: String(outCount),
        tone: outCount > 0 ? 'danger' : 'neutral',
      },
    ];
  });

  readonly showAddProductOverlay = signal(false);
  readonly showEditItemOverlay = signal(false);
  readonly selectedItemForEdit = signal<Item | null>(null);
  readonly selectedCatalogItems = signal<readonly Item[]>([]);
  readonly printDialogVisible = signal(false);
  readonly printDialogCandidates = signal<readonly BarcodeLabelPrintCandidate[]>([]);

  private lastPrintDialogSource: 'bulk' | 'single' | null = null;
  private searchTimeout: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    this.registerShortcuts();
    this.destroyRef.onDestroy(() => {
      if (this.searchTimeout) {
        clearTimeout(this.searchTimeout);
      }
    });

    this.loadItems();
    this.store.dispatch(InventoryActions.clearMutationStatus());

    effect(() => {
      if (!this.lastMutationSucceeded()) {
        return;
      }

      const mutationType = this.lastMutationType();
      if (mutationType === 'add-item') {
        if (this.showAddProductOverlay()) {
          this.showAddProductOverlay.set(false);
        }

        const item = this.lastAddedItem();
        if (item) {
          void this.promptPrintBarcode(item);
        }

        this.store.dispatch(InventoryActions.clearMutationStatus());
      }

      if (mutationType === 'update-item' && this.showEditItemOverlay()) {
        this.showEditItemOverlay.set(false);
        this.selectedItemForEdit.set(null);
        this.store.dispatch(InventoryActions.clearMutationStatus());
      }
    });
  }

  loadItems(): void {
    const gstGap = this.gstGapFilter();
    this.store.dispatch(
      InventoryActions.loadItemsRequested({
        query: {
          search: this.searchValue(),
          status: this.statusFilter(),
          pageNumber: this.pageNumber(),
          pageSize: this.pageSize(),
          ...(gstGap ? { gstGap } : {}),
        },
      }),
    );
  }

  onGstGapChange(gstGap: GstCatalogueGap | null): void {
    this.gstGapFilter.set(gstGap);
    this.pageNumber.set(1);
    void this.router?.navigate([], {
      relativeTo: this.route ?? undefined,
      queryParams: { gstGap: gstGap ?? null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
    this.loadItems();
  }

  onSearchChange(value: string): void {
    this.searchValue.set(value);
    if (this.searchTimeout) {
      clearTimeout(this.searchTimeout);
    }

    this.searchTimeout = setTimeout(() => {
      this.pageNumber.set(1);
      this.loadItems();
    }, 280);
  }

  onOpenAddProduct(): void {
    if (!this.canManageInventory() || this.definitionAccess.blockingMessage()) {
      return;
    }
    this.store.dispatch(InventoryActions.clearError());
    this.store.dispatch(InventoryActions.clearMutationStatus());
    this.showAddProductOverlay.set(true);
  }

  onCloseAddProduct(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.showAddProductOverlay.set(false);
  }

  onEditItem(item: Item): void {
    if (!this.canManageInventory()) {
      return;
    }
    this.store.dispatch(InventoryActions.clearError());
    this.store.dispatch(InventoryActions.clearMutationStatus());
    this.selectedItemForEdit.set(item);
    this.showEditItemOverlay.set(true);
  }

  onCloseEditItem(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.showEditItemOverlay.set(false);
  }

  onStatusFilterChange(statusFilter: ItemCatalogStatusFilter): void {
    this.statusFilter.set(statusFilter);
    this.pageNumber.set(1);
    this.loadItems();
  }

  onPageSizeChange(pageSize: number): void {
    this.pageSize.set(pageSize);
    this.pageNumber.set(1);
    this.loadItems();
  }

  onPageNumberChange(pageNumber: number): void {
    this.pageNumber.set(pageNumber);
    this.loadItems();
  }

  onTablePageChange(event: { page: number; rows: number }): void {
    this.pageNumber.set(event.page);
    this.pageSize.set(event.rows);
    this.loadItems();
  }

  onCatalogSelectionChange(items: readonly Item[]): void {
    this.selectedCatalogItems.set(items ?? []);
  }

  onPrintSelectedLabels(): void {
    if (!this.canManageInventory()) {
      return;
    }
    this.openPrintDialog(this.selectedCatalogItems(), 'bulk');
  }

  onPrintLabel(item: Item): void {
    if (!this.canManageInventory()) {
      return;
    }
    this.openPrintDialog([item], 'single');
  }

  onClosePrintDialog(): void {
    this.printDialogVisible.set(false);
    this.printDialogCandidates.set([]);
    this.lastPrintDialogSource = null;
  }

  onPrintDialogRequested(request: BarcodeLabelPrintRequest): void {
    this.inventoryService
      .printBarcodeLabels(request)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          const blob = response.body;
          if (blob) {
            try {
              this.blobDownloadService.openPdf(blob);
            } catch {
              this.blobDownloadService.download(blob, 'barcode-labels.pdf');
            }
          }

          if (this.lastPrintDialogSource === 'bulk') {
            this.selectedCatalogItems.set([]);
          }

          this.onClosePrintDialog();
        },
        error: () => {
          this.onClosePrintDialog();
        },
      });
  }

  private async promptPrintBarcode(item: Item): Promise<void> {
    const confirmed = await this.confirmService.confirm({
      title: this.translocoService.translate('inventory.printBarcode.prompt.header'),
      message: this.translocoService.translate('inventory.printBarcode.prompt.message'),
      confirmLabel: this.translocoService.translate('inventory.barcodeLabels.actions.print'),
      cancelLabel: this.translocoService.translate('common.cancel'),
      closeLabel: this.translocoService.translate('common.close'),
      tone: 'primary',
    });

    if (confirmed) {
      this.openPrintDialog([item], 'single');
    }
  }

  private openPrintDialog(items: readonly Item[], source: 'bulk' | 'single'): void {
    this.lastPrintDialogSource = source;
    const candidates = (items ?? []).map((item) => ({
      itemId: item.id,
      itemName: item.name,
      barcode: item.barcode,
      inventoryBatchId: null,
    }));

    this.printDialogCandidates.set(candidates);
    this.printDialogVisible.set(true);
  }

  private registerShortcuts(): void {
    const group = this.translocoService.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'inventory-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.translocoService.translate('common.search'),
          group,
          run: () => this.filterBar()?.focusSearch(),
        },
        {
          id: 'inventory-add',
          keys: 'n',
          displayKeys: ['N'],
          label: this.translocoService.translate('inventory.addNewProduct'),
          group,
          enabled: () => this.canManageInventory() && !this.definitionAccess.blockingMessage(),
          run: () => this.onOpenAddProduct(),
        },
        {
          id: 'inventory-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.translocoService.translate('sales.offlineReconciliation.refresh'),
          group,
          run: () => this.loadItems(),
        },
      ],
      this.destroyRef,
    );
  }
}
