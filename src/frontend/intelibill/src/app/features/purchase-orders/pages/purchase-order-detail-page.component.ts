import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnDestroy,
  OnInit,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbConfirmService,
  IbKbdComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowLeft,
  LucideInbox,
  LucideLock,
  LucidePencil,
  LucidePrinter,
  LucideRefreshCw,
  LucideSend,
  LucideTrash,
  LucideX,
} from '@lucide/angular';

import type { LocalizedError } from '../../../core/i18n/api-error-message.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { PurchaseOrderDetailLinesComponent } from '../components/purchase-order-detail-lines.component';
import { PurchaseOrderReceiptHistoryComponent } from '../components/purchase-order-receipt-history.component';
import { ReceivePurchaseOrderDialogComponent } from '../components/receive-purchase-order-dialog.component';
import { PurchaseOrderDetail, PurchaseOrderStatus } from '../services/purchase-order.service';
import { PurchaseReceivingAccess } from '../services/purchase-receiving-access';
import type { ReceivingCommand } from '../services/receiving.models';
import { PurchaseOrdersFacade } from '../state/purchase-orders.facade';
import { PurchaseOrderBuilderPageComponent } from './purchase-order-builder-page.component';

@Component({
  selector: 'app-purchase-order-detail-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    TranslocoPipe,
    PageSkeletonComponent,
    LocaleMoneyPipe,
    LocaleBusinessDatePipe,
    LocaleInstantPipe,
    IbButtonDirective,
    IbKbdComponent,
    IbTagComponent,
    LucideArrowLeft,
    LucideInbox,
    LucideLock,
    LucidePencil,
    LucidePrinter,
    LucideRefreshCw,
    LucideSend,
    LucideTrash,
    LucideX,
    DefinitionAccessNoticeComponent,
    ReceivePurchaseOrderDialogComponent,
    PurchaseOrderDetailLinesComponent,
    PurchaseOrderReceiptHistoryComponent,
    PurchaseOrderBuilderPageComponent,
  ],
  templateUrl: './purchase-order-detail-page.component.html',
  styleUrl: './purchase-order-detail-page.component.scss',
})
export class PurchaseOrderDetailPageComponent implements OnInit, OnDestroy {
  protected readonly facade = inject(PurchaseOrdersFacade);
  readonly localizedError =
    this.facade.localizedError ?? signal<LocalizedError | undefined>(undefined);
  protected readonly permissions = inject(ShopPermissionsService);
  protected readonly receivingAccess = new PurchaseReceivingAccess();
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly confirmService = inject(IbConfirmService);
  private readonly translocoService = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);

  protected cancelReason = '';
  protected closeReason = '';
  protected showReceiveDialog = signal(false);
  protected showEditOverlay = signal(false);
  protected editingPoId = signal<string | null>(null);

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
        this.showEditOverlay.set(false);
        untracked(() => this.facade.clearDetail());
      } else {
        untracked(() => this.ngOnInit());
      }
    });
    this.registerScreenShortcuts();
  }

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('purchaseOrderId');
    if (id) {
      this.facade.loadDetail(id);
    }
  }

  ngOnDestroy(): void {
    this.facade.clearDetail();
  }

  protected goBack(): void {
    void this.router.navigate(['/inventory/purchase-orders']);
  }

  protected refreshDetail(): void {
    const id = this.route.snapshot.paramMap.get('purchaseOrderId');
    if (id) {
      this.facade.loadDetail(id);
    }
  }

  protected summaryCards(order: PurchaseOrderDetail): Array<{
    labelKey: string;
    value: number;
    variant: 'count' | 'money' | 'progress';
    tone: string;
  }> {
    return [
      { labelKey: 'purchaseOrders.lineCount', value: order.lines.length, variant: 'count', tone: 'amber' },
      { labelKey: 'purchaseOrders.summary.receivedProgress', value: 0, variant: 'progress', tone: 'terracotta' },
      { labelKey: 'purchaseOrders.expectedTotal', value: order.expectedTotal, variant: 'money', tone: 'sage' },
      { labelKey: 'purchaseOrders.receipts.title', value: order.receipts?.length ?? 0, variant: 'count', tone: 'ink' },
    ];
  }

  protected totalExpectedQuantity(order: PurchaseOrderDetail): number {
    return order.lines.reduce((total, line) => total + line.expectedQuantity, 0);
  }

  protected totalReceivedQuantity(order: PurchaseOrderDetail): number {
    return order.lines.reduce((total, line) => total + (line.receivedQuantity ?? 0), 0);
  }

  protected receivingProgressPercent(order: PurchaseOrderDetail): number {
    const expected = this.totalExpectedQuantity(order);
    if (expected <= 0) {
      return 0;
    }
    return Math.min(100, Math.round((this.totalReceivedQuantity(order) / expected) * 100));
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

  protected openEditOverlay(purchaseOrderId: string): void {
    this.editingPoId.set(purchaseOrderId);
    this.showEditOverlay.set(true);
  }

  protected closeEditOverlay(): void {
    const id = this.editingPoId();
    this.showEditOverlay.set(false);
    this.editingPoId.set(null);
    if (id) {
      this.facade.loadDetail(id);
    }
  }

  protected placeOrder(purchaseOrderId: string): void {
    if (!this.receivingAccess.hint.blockingMessage()) {
      this.facade.placeOrder(purchaseOrderId);
    }
  }

  protected openPrintView(purchaseOrderId: string): void {
    window.open(`/inventory/purchase-orders/${purchaseOrderId}/print`, '_blank');
  }

  protected deleteDraft(purchaseOrderId: string): void {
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
          this.facade.deleteDraft(purchaseOrderId);
        }
      });
  }

  protected cancelOrder(purchaseOrderId: string): void {
    const reason = this.cancelReason.trim();
    if (!reason) {
      return;
    }
    this.facade.cancelOrder(purchaseOrderId, { reason });
    this.cancelReason = '';
  }

  protected closeOrder(purchaseOrderId: string): void {
    const reason = this.closeReason.trim();
    if (!reason) {
      return;
    }
    this.facade.closeOrder(purchaseOrderId, { reason });
    this.closeReason = '';
  }

  protected receiveOrder(purchaseOrderId: string, payload: ReceivingCommand): void {
    this.facade.receiveOrder(purchaseOrderId, payload);
  }

  private registerScreenShortcuts(): void {
    const group = this.translocoService.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'po-detail-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.translocoService.translate('tills.refresh'),
          group,
          enabled: () => !this.showReceiveDialog() && !this.showEditOverlay(),
          run: () => this.refreshDetail(),
        },
        {
          id: 'po-detail-print',
          keys: 'p',
          displayKeys: ['P'],
          label: this.translocoService.translate('purchaseOrders.actions.print'),
          group,
          enabled: () => !this.showReceiveDialog() && !this.showEditOverlay() && !!this.facade.selectedOrder(),
          run: () => {
            const order = this.facade.selectedOrder();
            if (order) {
              this.openPrintView(order.purchaseOrderId);
            }
          },
        },
      ],
      this.destroyRef,
    );
  }
}
