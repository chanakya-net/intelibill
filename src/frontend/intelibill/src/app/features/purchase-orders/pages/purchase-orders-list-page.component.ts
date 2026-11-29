import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  ViewChild,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideEllipsisVertical,
  LucideInbox,
  LucidePencil,
  LucidePlus,
  LucideRefreshCw,
  LucideSearch,
  LucideSend,
  LucideTrash,
} from '@lucide/angular';
import { ConfirmationService, MenuItem } from 'primeng/api';
import { ConfirmDialogModule } from 'primeng/confirmdialog';
import { DatePickerModule } from 'primeng/datepicker';
import { Menu, MenuModule } from 'primeng/menu';
import { PaginatorModule } from 'primeng/paginator';
import { SelectModule } from 'primeng/select';
import { TableModule } from 'primeng/table';
import { startWith } from 'rxjs';

import type { LocalizedError } from '../../../core/i18n/api-error-message.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { formatLocalIsoDate, parseDateOnlyAsLocalDate } from '../../../shared/utils/date-time.util';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { ReceivePurchaseOrderDialogComponent } from '../components/receive-purchase-order-dialog.component';
import {
  DEFAULT_PURCHASE_ORDER_LIST_FILTERS,
  PurchaseOrderDetail,
  PurchaseOrderListFilters,
  PurchaseOrderListItem,
  PurchaseOrderStatus,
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
    TranslocoPipe,
    LocaleMoneyPipe,
    LocaleInstantPipe,
    IbButtonDirective,
    IbKbdComponent,
    IbTagComponent,
    LucideEllipsisVertical,
    LucideInbox,
    LucidePencil,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    LucideSend,
    LucideTrash,
    ConfirmDialogModule,
    DatePickerModule,
    MenuModule,
    PaginatorModule,
    SelectModule,
    TableModule,
    DefinitionAccessNoticeComponent,
    ReceivePurchaseOrderDialogComponent,
    PurchaseOrderBuilderPageComponent,
  ],
  providers: [ConfirmationService],
  templateUrl: './purchase-orders-list-page.component.html',
  styleUrl: './purchase-orders-list-page.component.scss',
})
export class PurchaseOrdersListPageComponent implements OnInit {
  protected readonly facade = inject(PurchaseOrdersFacade);
  readonly localizedError =
    this.facade.localizedError ?? signal<LocalizedError | undefined>(undefined);
  protected readonly permissions = inject(ShopPermissionsService);
  protected readonly receivingAccess = new PurchaseReceivingAccess();
  private readonly router = inject(Router);
  private readonly confirmationService = inject(ConfirmationService);
  private readonly translocoService = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly activeLang = toSignal(
    this.translocoService.langChanges$.pipe(startWith(this.translocoService.getActiveLang())),
    { initialValue: this.translocoService.getActiveLang() },
  );

  @ViewChild('poSearchInput') private readonly poSearchInput?: ElementRef<HTMLInputElement>;

  protected readonly showBuilderOverlay = signal(false);
  protected readonly editingPoId = signal<string | null>(null);
  protected readonly showReceiveDialog = signal(false);
  protected readonly receivingPoId = signal<string | null>(null);
  protected readonly actionOrder = signal<PurchaseOrderListItem | null>(null);
  protected readonly orderDateFromValue = signal<Date | null>(null);
  protected readonly orderDateToValue = signal<Date | null>(null);

  protected readonly statusOptions: { labelKey: string; value: PurchaseOrderStatus | '' }[] = [
    { labelKey: 'common.all', value: '' },
    { labelKey: 'purchaseOrders.status.Draft', value: 'Draft' },
    { labelKey: 'purchaseOrders.status.Placed', value: 'Placed' },
    { labelKey: 'purchaseOrders.status.PartiallyReceived', value: 'PartiallyReceived' },
    { labelKey: 'purchaseOrders.status.Received', value: 'Received' },
    { labelKey: 'purchaseOrders.status.Closed', value: 'Closed' },
    { labelKey: 'purchaseOrders.status.Cancelled', value: 'Cancelled' },
  ];

  protected readonly actionMenuItems = computed<MenuItem[]>(() => {
    this.activeLang();
    const order = this.actionOrder();
    if (!order || !this.permissions.canManagePurchaseOrders()) {
      return [];
    }
    if (order.status === 'Draft') {
      return [
        this.actionItem('purchaseOrders.editPo', () => this.openEditOrder(order.purchaseOrderId)),
        {
          ...this.actionItem('purchaseOrders.actions.placeOrder', () =>
            this.placeOrder(order.purchaseOrderId),
          ),
          disabled: !!this.receivingAccess.hint.blockingMessage(),
        },
        this.actionItem('purchaseOrders.actions.deleteDraft', () =>
          this.deleteDraft(order.purchaseOrderId),
        ),
      ];
    }
    if (this.isReceivableStatus(order.status)) {
      return [
        this.actionItem(this.receivingAccess.label(order.status), () =>
          this.openReceiveOrder(order.purchaseOrderId),
        ),
      ];
    }
    return [];
  });

  protected get filters(): PurchaseOrderListFilters {
    return this.facade.filters();
  }

  protected get pagination(): { totalCount: number; pageNumber: number; pageSize: number } {
    return this.facade.pagination();
  }

  protected get first(): number {
    return Math.max(0, (this.pagination.pageNumber - 1) * this.pagination.pageSize);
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
        this.showReceiveDialog.set(false);
        this.receivingPoId.set(null);
        this.showBuilderOverlay.set(false);
      } else {
        untracked(() => this.facade.loadOrders(this.facade.filters()));
      }
    });
    this.registerScreenShortcuts();
  }

  ngOnInit(): void {
    this.facade.loadOrders(DEFAULT_PURCHASE_ORDER_LIST_FILTERS);
  }

  protected summaryCards(): Array<{
    labelKey: string;
    value: number;
    variant: 'count' | 'money' | 'progress';
    tone: string;
  }> {
    return [
      { labelKey: 'purchaseOrders.summary.totalOrders', value: this.pagination.totalCount, variant: 'count', tone: 'amber' },
      { labelKey: 'purchaseOrders.summary.pendingReceipt', value: this.pendingReceiptCount(), variant: 'count', tone: 'sage' },
      { labelKey: 'purchaseOrders.summary.receivedProgress', value: this.totalReceivedQuantity(), variant: 'progress', tone: 'terracotta' },
      { labelKey: 'purchaseOrders.summary.expectedTotal', value: this.totalExpectedValue(), variant: 'money', tone: 'ink' },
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
    this.facade.loadOrders({ search, page: 1 });
  }

  protected onStatusChange(status: PurchaseOrderStatus | ''): void {
    this.facade.loadOrders({ status, page: 1 });
  }

  protected onOrderDateFromChange(orderDateFrom: Date | string | null): void {
    this.orderDateFromValue.set(this.toDatePickerValue(orderDateFrom));
    this.facade.loadOrders({ orderDateFrom: this.toFilterDateValue(orderDateFrom), page: 1 });
  }

  protected onOrderDateToChange(orderDateTo: Date | string | null): void {
    this.orderDateToValue.set(this.toDatePickerValue(orderDateTo));
    this.facade.loadOrders({ orderDateTo: this.toFilterDateValue(orderDateTo), page: 1 });
  }

  protected clearFilters(): void {
    this.orderDateFromValue.set(null);
    this.orderDateToValue.set(null);
    this.facade.resetListFilters();
    this.facade.loadOrders(DEFAULT_PURCHASE_ORDER_LIST_FILTERS);
  }

  protected onPageChange(event: { page?: number; rows?: number }): void {
    const pageSize = event.rows ?? this.pagination.pageSize;
    const page = pageSize !== this.pagination.pageSize ? 1 : (event.page ?? 0) + 1;
    this.facade.loadOrders({ page, pageSize });
  }

  protected openOrder(purchaseOrderId: string): void {
    void this.router.navigate(['/inventory/purchase-orders', purchaseOrderId]);
  }

  protected openActionMenu(order: PurchaseOrderListItem, event: Event, menu: Menu): void {
    event.stopPropagation();
    this.actionOrder.set(order);
    queueMicrotask(() => menu.toggle(event));
  }

  protected canOpenActionMenu(order: PurchaseOrderListItem): boolean {
    return this.permissions.canManagePurchaseOrders() && (order.status === 'Draft' || this.isReceivableStatus(order.status));
  }

  protected openEditOrder(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
    this.editingPoId.set(purchaseOrderId);
    this.showBuilderOverlay.set(true);
  }

  protected deleteDraft(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
    this.confirmationService.confirm({
      message: this.translocoService.translate('purchaseOrders.dialog.deleteDraftBody'),
      header: this.translocoService.translate('purchaseOrders.dialog.deleteDraftTitle'),
      acceptButtonStyleClass: 'p-button-danger',
      rejectButtonStyleClass: 'p-button-secondary p-button-text',
      accept: () => this.confirmDeleteDraft(purchaseOrderId),
    });
  }

  protected placeOrder(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
    if (!this.receivingAccess.hint.blockingMessage()) {
      this.facade.placeOrder(purchaseOrderId);
    }
  }

  protected openReceiveOrder(purchaseOrderId: string, event?: Event): void {
    event?.stopPropagation();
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

  protected closeBuilder(): void {
    this.showBuilderOverlay.set(false);
    this.editingPoId.set(null);
    this.facade.loadOrders(this.facade.filters());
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

  private actionItem(labelKey: string, command: () => void): MenuItem {
    return { label: this.translocoService.translate(labelKey), command };
  }

  private isReceivableStatus(status: PurchaseOrderStatus): boolean {
    return status === 'Placed' || status === 'PartiallyReceived' || status === 'Received' || status === 'Closed';
  }

  private toDatePickerValue(value: Date | string | null): Date | null {
    if (value instanceof Date) {
      return value;
    }
    return value ? parseDateOnlyAsLocalDate(value) : null;
  }

  private toFilterDateValue(value: Date | string | null): string {
    if (!value) {
      return '';
    }
    return typeof value === 'string' ? value : formatLocalIsoDate(value);
  }
}
