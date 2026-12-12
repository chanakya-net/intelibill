import { ShopContextService } from '../../../core/context/shop-context.service';
import { localizedErrorSignal } from '../../../core/i18n/localized-error-signal';
import { CommonModule, DOCUMENT } from '@angular/common';
import {
  type ElementRef,
  type OnInit,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ViewChild,
  computed,
  effect,
  inject,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  IbSearchDebounce,
  IbButtonDirective,
  IbConfirmService,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbPaginationComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbKpiTone,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideEllipsisVertical,
  LucideFunnelX,
  LucideInbox,
  LucidePencil,
  LucidePlus,
  LucideRefreshCw,
  LucideSearch,
  LucideSend,
  LucideTrash,
} from '@lucide/angular';

import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { ReceivePurchaseOrderDialogComponent } from '../components/receive-purchase-order-dialog.component';
import {
  type PurchaseOrderDetail,
  type PurchaseOrderListFilters,
  type PurchaseOrderListItem,
  type PurchaseOrderStatus,
  DEFAULT_PURCHASE_ORDER_LIST_FILTERS,
} from '../services/purchase-order.service';
import { PurchaseReceivingAccess } from '../services/purchase-receiving-access';
import type { ReceivingCommand } from '../services/receiving.models';
import { PurchaseOrdersFacade } from '../state/purchase-orders.facade';
import { PurchaseOrderBuilderPageComponent } from './purchase-order-builder-page.component';

@Component({
  selector: 'app-purchase-orders-list-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    TranslocoPipe,
    PageSkeletonComponent,
    LocaleMoneyPipe,
    LocaleInstantPipe,
    IbButtonDirective,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbPaginationComponent,
    IbTagComponent,
    LucideEllipsisVertical,
    LucideFunnelX,
    LucideInbox,
    LucidePencil,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    LucideSend,
    LucideTrash,
    DefinitionAccessNoticeComponent,
    ReceivePurchaseOrderDialogComponent,
    PurchaseOrderBuilderPageComponent,
  ],
  templateUrl: './purchase-orders-list-page.component.html',
  styleUrl: './purchase-orders-list-page.component.scss',
})
export class PurchaseOrdersListPageComponent implements OnInit {
  protected readonly facade = inject(PurchaseOrdersFacade);
  readonly localizedError =
    localizedErrorSignal(this.facade.localizedError);
  protected readonly permissions = inject(ShopPermissionsService);
  protected readonly receivingAccess = new PurchaseReceivingAccess();
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private readonly confirmService = inject(IbConfirmService);
  private readonly translocoService = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly search = new IbSearchDebounce();
  private readonly shopContext = inject(ShopContextService);

  @ViewChild('poSearchInput') private readonly poSearchInput?: ElementRef<HTMLInputElement>;

  protected readonly showBuilderOverlay = signal(false);
  protected readonly editingPoId = signal<string | null>(null);
  protected readonly showReceiveDialog = signal(false);
  protected readonly receivingPoId = signal<string | null>(null);
  protected readonly actionOrder = signal<PurchaseOrderListItem | null>(null);
  protected readonly actionMenuPosition = signal<{ readonly top: number; readonly right: number } | null>(null);
  protected readonly searchValue = linkedSignal(computed(() => this.filters.search));
  protected readonly orderDateFromValue = signal('');
  protected readonly orderDateToValue = signal('');

  protected readonly statusOptions: { labelKey: string; value: PurchaseOrderStatus | '' }[] = [
    { labelKey: 'common.all', value: '' },
    { labelKey: 'purchaseOrders.status.Draft', value: 'Draft' },
    { labelKey: 'purchaseOrders.status.Placed', value: 'Placed' },
    { labelKey: 'purchaseOrders.status.PartiallyReceived', value: 'PartiallyReceived' },
    { labelKey: 'purchaseOrders.status.Received', value: 'Received' },
    { labelKey: 'purchaseOrders.status.Closed', value: 'Closed' },
    { labelKey: 'purchaseOrders.status.Cancelled', value: 'Cancelled' },
  ];

  protected get filters(): PurchaseOrderListFilters {
    return this.facade.filters();
  }

  protected get pagination(): { totalCount: number; pageNumber: number; pageSize: number } {
    return this.facade.pagination();
  }

  protected get receivingOrder(): PurchaseOrderDetail | null {
    const order = this.facade.selectedOrder();
    return order?.purchaseOrderId === this.receivingPoId() ? order : null;
  }

  constructor() {
    let wasHidden = false;
    effect(() => {
      const hidden = this.receivingAccess.securityHidden();
      if (hidden === wasHidden) {
        return;
      }
      wasHidden = hidden;
      if (hidden) {
        this.search.cancel();
        this.showReceiveDialog.set(false);
        this.receivingPoId.set(null);
        this.showBuilderOverlay.set(false);
        this.closeActionMenu();
      } else {
        untracked(() => this.facade.loadOrders(this.facade.filters()));
      }
    });
    this.registerMenuDismissHandlers();
    this.registerScreenShortcuts();
  }

  ngOnInit(): void {
    this.facade.loadOrders(DEFAULT_PURCHASE_ORDER_LIST_FILTERS);
  }

  protected summaryCards(): Array<{
    labelKey: string;
    value: number;
    variant: 'count' | 'money' | 'progress';
    tone: IbKpiTone;
  }> {
    const pendingCount = this.pendingReceiptCount();
    return [
      { labelKey: 'purchaseOrders.summary.totalOrders', value: this.pagination.totalCount, variant: 'count', tone: 'neutral' },
      {
        labelKey: 'purchaseOrders.summary.pendingReceipt',
        value: pendingCount,
        variant: 'count',
        tone: pendingCount > 0 ? 'warn' : 'neutral',
      },
      {
        labelKey: 'purchaseOrders.summary.receivedProgress',
        value: this.totalReceivedQuantity(),
        variant: 'progress',
        tone: 'success',
      },
      {
        labelKey: 'purchaseOrders.summary.expectedTotal',
        value: this.totalExpectedValue(),
        variant: 'money',
        tone: 'primary',
      },
    ];
  }

  protected directoryMetrics(): Array<{ labelKey: string; value: number; variant: 'count' | 'money' }> {
    return [
      { labelKey: 'purchaseOrders.summary.expectedTotal', value: this.totalExpectedValue(), variant: 'money' },
      { labelKey: 'purchaseOrders.summary.pendingReceipt', value: this.pendingReceiptCount(), variant: 'count' },
      { labelKey: 'purchaseOrders.summary.filteredRows', value: this.facade.orders().length, variant: 'count' },
    ];
  }

  protected refreshOrders(): void {
    this.facade.loadOrders(this.facade.filters());
  }

  protected openNewOrder(): void {
    if (this.receivingAccess.hint.blockingMessage()) {
      return;
    }
    this.editingPoId.set(null);
    this.showBuilderOverlay.set(true);
  }

  protected onSearchChange(search: string): void {
    this.searchValue.set(search);
    const epoch = this.shopContext.epoch();
    this.search.schedule(search, () => {
      if (epoch !== this.shopContext.epoch() || this.shopContext.transitioning() || this.receivingAccess.securityHidden()) return;
      this.facade.loadOrders({ search, page: 1 });
    });
  }

  protected onStatusChange(status: PurchaseOrderStatus | ''): void {
    this.facade.loadOrders({ status, page: 1 });
  }

  protected onOrderDateFromChange(orderDateFrom: Date | string | null): void {
    const value = this.toFilterDateValue(orderDateFrom);
    this.orderDateFromValue.set(value);
    this.facade.loadOrders({ orderDateFrom: value, page: 1 });
  }

  protected onOrderDateToChange(orderDateTo: Date | string | null): void {
    const value = this.toFilterDateValue(orderDateTo);
    this.orderDateToValue.set(value);
    this.facade.loadOrders({ orderDateTo: value, page: 1 });
  }

  protected clearFilters(): void {
    this.search.cancel();
    this.searchValue.set('');
    this.orderDateFromValue.set('');
    this.orderDateToValue.set('');
    this.facade.resetListFilters();
    this.facade.loadOrders(DEFAULT_PURCHASE_ORDER_LIST_FILTERS);
  }

  protected onIbPageChange(page: number): void {
    this.facade.loadOrders({ page, pageSize: this.pagination.pageSize });
  }

  protected onPageSizeChange(pageSize: number): void {
    this.facade.loadOrders({ page: 1, pageSize: Number(pageSize) });
  }

  protected openOrder(purchaseOrderId: string): void {
    this.closeActionMenu();
    void this.router.navigate(['/inventory/purchase-orders', purchaseOrderId]);
  }

  protected toggleActionMenu(order: PurchaseOrderListItem, event: Event): void {
    event.stopPropagation();
    if (this.actionOrder()?.purchaseOrderId === order.purchaseOrderId) {
      this.closeActionMenu();
      return;
    }
    const trigger = event.currentTarget instanceof HTMLElement ? event.currentTarget : null;
    const rect = trigger?.getBoundingClientRect();
    const viewportWidth = this.document.defaultView?.innerWidth ?? 1024;
    this.actionMenuPosition.set(
      rect
        ? { top: rect.bottom + 4, right: Math.max(8, viewportWidth - rect.right) }
        : { top: 64, right: 16 },
    );
    this.actionOrder.set(order);
  }

  protected closeActionMenu(): void {
    this.actionOrder.set(null);
    this.actionMenuPosition.set(null);
  }

  protected canOpenActionMenu(order: PurchaseOrderListItem): boolean {
    return this.permissions.canManagePurchaseOrders() && (order.status === 'Draft' || this.isReceivableStatus(order.status));
  }

  protected openEditOrder(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
    this.closeActionMenu();
    this.editingPoId.set(purchaseOrderId);
    this.showBuilderOverlay.set(true);
  }

  protected deleteDraft(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
    this.closeActionMenu();
    void this.confirmService
      .confirm({
        title: this.translocoService.translate('purchaseOrders.dialog.deleteDraftTitle'),
        message: this.translocoService.translate('purchaseOrders.dialog.deleteDraftBody'),
        confirmLabel: this.translocoService.translate('purchaseOrders.actions.confirmDelete'),
        cancelLabel: this.translocoService.translate('common.cancel'),
        closeLabel: this.translocoService.translate('common.close'),
        tone: 'danger',
      })
      .then((confirmed) => {
        if (confirmed) {
          this.confirmDeleteDraft(purchaseOrderId);
        }
      });
  }

  protected placeOrder(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
    this.closeActionMenu();
    if (!this.receivingAccess.hint.blockingMessage()) {
      this.facade.placeOrder(purchaseOrderId);
    }
  }

  protected openReceiveOrder(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
    this.closeActionMenu();
    if (this.receivingAccess.securityHidden()) {
      return;
    }
    this.receivingPoId.set(purchaseOrderId);
    this.showReceiveDialog.set(true);
    this.facade.loadDetail(purchaseOrderId);
  }

  protected onReceiveDialogVisibleChange(visible: boolean): void {
    this.showReceiveDialog.set(visible);
    if (!visible) {
      this.closeReceiveDialog();
    }
  }

  protected receiveOrder(purchaseOrderId: string, payload: ReceivingCommand): void {
    this.facade.receiveOrder(purchaseOrderId, payload);
  }

  protected closeReceiveDialog(): void {
    this.showReceiveDialog.set(false);
    this.receivingPoId.set(null);
    this.facade.loadOrders(this.facade.filters());
  }

  protected confirmDeleteDraft(purchaseOrderId: string): void {
    this.facade.deleteDraft(purchaseOrderId);
  }

  protected closeBuilder(shouldRefresh = false): void {
    this.showBuilderOverlay.set(false);
    this.editingPoId.set(null);
    if (shouldRefresh) {
      this.facade.loadOrders(this.facade.filters());
    }
  }

  protected receivedProgress(receivedQuantity: number, expectedQuantity: number): string {
    return `${receivedQuantity} / ${expectedQuantity}`;
  }

  protected pendingReceiptCount(): number {
    return this.facade.orders().filter((o) => o.status === 'Placed' || o.status === 'PartiallyReceived').length;
  }

  protected totalExpectedValue(): number {
    return this.facade.orders().reduce((total, order) => total + order.expectedTotal, 0);
  }

  protected totalExpectedQuantity(): number {
    return this.facade.orders().reduce((total, order) => total + order.expectedQuantity, 0);
  }

  protected totalReceivedQuantity(): number {
    return this.facade.orders().reduce((total, order) => total + order.receivedQuantity, 0);
  }

  protected statusClass(status: PurchaseOrderStatus): string {
    return status === 'PartiallyReceived' ? 'partial' : status.toLowerCase();
  }

  protected statusTagTone(status: PurchaseOrderStatus): IbTagTone {
    switch (status) {
      case 'Draft':
        return 'info';
      case 'Placed':
        return 'primary';
      case 'PartiallyReceived':
        return 'warn';
      case 'Received':
        return 'success';
      case 'Cancelled':
        return 'danger';
      default:
        return 'neutral';
    }
  }

  private registerScreenShortcuts(): void {
    const group = this.translocoService.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'po-list-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.translocoService.translate('common.search'),
          group,
          enabled: () => !this.showBuilderOverlay() && !this.showReceiveDialog(),
          run: () => this.poSearchInput?.nativeElement.focus(),
        },
        {
          id: 'po-list-new',
          keys: 'n',
          displayKeys: ['N'],
          label: this.translocoService.translate('purchaseOrders.newPo'),
          group,
          enabled: () =>
            !this.showBuilderOverlay() &&
            !this.showReceiveDialog() &&
            this.permissions.canManagePurchaseOrders() &&
            !this.receivingAccess.hint.blockingMessage(),
          run: () => this.openNewOrder(),
        },
        {
          id: 'po-list-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.translocoService.translate('tills.refresh'),
          group,
          enabled: () => !this.showBuilderOverlay() && !this.showReceiveDialog(),
          run: () => this.refreshOrders(),
        },
      ],
      this.destroyRef,
    );
  }

  private registerMenuDismissHandlers(): void {
    const onClick = () => {
      if (this.actionOrder()) {
        this.closeActionMenu();
      }
    };
    const onKeydown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && this.actionOrder()) {
        this.closeActionMenu();
      }
    };
    this.document.addEventListener('click', onClick);
    this.document.addEventListener('keydown', onKeydown);
    this.destroyRef.onDestroy(() => {
      this.document.removeEventListener('click', onClick);
      this.document.removeEventListener('keydown', onKeydown);
    });
  }

  protected isReceivableStatus(status: PurchaseOrderStatus): boolean {
    return status === 'Placed' || status === 'PartiallyReceived' || status === 'Received' || status === 'Closed';
  }

  private toFilterDateValue(value: Date | string | null): string {
    if (!value) {
      return '';
    }
    return typeof value === 'string' ? value : formatLocalIsoDate(value);
  }
}
