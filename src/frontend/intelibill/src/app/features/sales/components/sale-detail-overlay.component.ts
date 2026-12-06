import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  computed,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  IbButtonDirective,
  IbDialogComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideBan, LucidePrinter, LucideUndo2 } from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import {
  getPaymentMethodLabel,
  type GstCreditNoteStatus,
  type SaleReturnDto,
} from '../services/sale.models';
import { SalesFacade } from '../state/sales.facade';
import { openDetachedPrintWindow } from '../utils/print-window';
import { SaleCancellationRecordComponent } from './sale-cancellation-record.component';
import { SaleCancellationDialogComponent } from './sale-detail/sale-cancellation-dialog.component';
import { SaleLineItemsTableComponent } from './sale-detail/sale-line-items-table.component';
import { SaleReturnPreviewDialogComponent } from './sale-detail/sale-return-preview-dialog.component';
import { SaleSummaryPanelComponent } from './sale-detail/sale-summary-panel.component';
import { SaleVoidReturnDialogComponent } from './sale-detail/sale-void-return-dialog.component';

@Component({
  selector: 'app-sale-detail-overlay',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    IbButtonDirective,
    IbDialogComponent,
    IbTagComponent,
    LucideBan,
    LucidePrinter,
    LucideUndo2,
    SaleCancellationDialogComponent,
    SaleCancellationRecordComponent,
    SaleLineItemsTableComponent,
    SaleReturnPreviewDialogComponent,
    SaleSummaryPanelComponent,
    SaleVoidReturnDialogComponent,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  templateUrl: './sale-detail-overlay.component.html',
  styleUrl: './sale-detail-overlay.component.scss',
})
export class SaleDetailOverlayComponent {
  private readonly salesFacade = inject(SalesFacade);
  private readonly authService = inject(AuthService);
  private readonly transloco = inject(TranslocoService);
  private readonly activeLanguage = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  @Input() visible = false;
  @Output() readonly cancellationCompleted = new EventEmitter<void>();
  @Output() readonly visibleChange = new EventEmitter<boolean>();

  readonly sale = this.salesFacade.selectedSale;
  readonly isLoading = this.salesFacade.loadingSaleDetail;
  readonly errorMessage = this.salesFacade.errorMessage;

  readonly showReturnPreview = signal(false);
  readonly showCancellation = signal(false);
  readonly cancellationSecurityRefused = signal(false);
  readonly showVoidReturn = signal(false);
  readonly selectedReturnToVoid = signal<SaleReturnDto | null>(null);
  readonly gstCreditNoteStatusKeys: Readonly<Record<GstCreditNoteStatus, string>> = {
    Issued: 'sales.gstCreditNote.status.issued',
    Cancelled: 'sales.gstCreditNote.status.cancelled',
  };

  readonly activeShopRole = computed(() => {
    const session = this.authService.session();
    if (!session) {
      return '';
    }
    const activeShop =
      session.shops.find((shop) => shop.shopId === session.activeShopId) ??
      session.shops.find((shop) => shop.isDefault);
    return activeShop?.role ?? '';
  });

  readonly canCancel = computed(
    () =>
      !!this.sale() &&
      this.sale()?.status !== 'Cancelled' &&
      !!this.sale()?.document &&
      !!this.sale()?.version &&
      ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );

  readonly returnableItems = computed(
    () => this.sale()?.items.filter((item) => item.returnableQuantity > 0) ?? [],
  );

  readonly paymentMethodLabel = computed(() => {
    this.activeLanguage();
    return this.transloco.translate(this.paymentMethodLabelKey(this.sale()?.paymentMethod ?? 0));
  });

  readonly customerName = computed(() => {
    this.activeLanguage();
    return this.sale()?.customerName || this.transloco.translate('sales.invoice.walkInCustomer');
  });

  readonly canPreviewReturns = computed(() => {
    const role = this.activeShopRole().toLowerCase();
    return (
      this.sale()?.status !== 'Cancelled' &&
      ['owner', 'manager', 'staff'].includes(role) &&
      this.returnableItems().length > 0
    );
  });

  readonly canSubmitReturns = computed(
    () =>
      this.sale()?.status !== 'Cancelled' &&
      ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );

  cancellationSaved(): void {
    this.cancellationSecurityRefused.set(false);
    const id = this.sale()?.saleId;
    if (id) {
      this.salesFacade.loadSaleDetail(id);
    }
    this.cancellationCompleted.emit();
  }

  openReturnPreview(): void {
    if (!this.sale() || !this.canPreviewReturns()) {
      return;
    }
    this.showReturnPreview.set(true);
  }

  closeReturnPreview(): void {
    this.showReturnPreview.set(false);
  }

  openVoidReturn(saleReturn: SaleReturnDto): void {
    if (!this.canSubmitReturns() || saleReturn.isVoided) {
      return;
    }
    this.selectedReturnToVoid.set(saleReturn);
    this.showVoidReturn.set(true);
  }

  closeVoidReturn(): void {
    this.showVoidReturn.set(false);
    this.selectedReturnToVoid.set(null);
  }

  printA4(): void {
    const saleId = this.sale()?.saleId;
    if (saleId) {
      openDetachedPrintWindow(`/sales/${saleId}/print?template=a4`);
    }
  }

  printThermal(): void {
    const saleId = this.sale()?.saleId;
    if (saleId) {
      openDetachedPrintWindow(`/sales/${saleId}/print?template=thermal`);
    }
  }

  printGstCreditNote(saleReturn: SaleReturnDto): void {
    if (!saleReturn.gstCreditNote) {
      return;
    }
    openDetachedPrintWindow(
      `/sales/returns/${encodeURIComponent(saleReturn.saleReturnId)}/credit-note/print`,
    );
  }

  onClose(): void {
    this.closeReturnPreview();
    this.showCancellation.set(false);
    this.cancellationSecurityRefused.set(false);
    this.closeVoidReturn();
    this.visibleChange.emit(false);
  }

  returnStatusLabel(saleReturn: SaleReturnDto): string {
    return this.transloco.translate(saleReturn.isVoided ? 'sales.invoice.voided' : 'common.active');
  }

  returnStatusTone(saleReturn: SaleReturnDto): IbTagTone {
    return saleReturn.isVoided ? 'neutral' : 'success';
  }

  returnStatusSeverity(
    saleReturn: SaleReturnDto,
  ): 'success' | 'info' | 'warn' | 'danger' | 'secondary' {
    return saleReturn.isVoided ? 'secondary' : 'success';
  }

  returnFooterNote(): string {
    return this.transloco.translate(
      this.canPreviewReturns()
        ? 'sales.detail.returnFooterAvailable'
        : 'sales.detail.returnFooterUnavailable',
    );
  }

  private paymentMethodLabelKey(method: number): string {
    const label = getPaymentMethodLabel(method).toLowerCase();
    return ['cash', 'upi', 'card', 'credit'].includes(label)
      ? `sales.newSale.paymentMethods.${label}`
      : 'shops.unknown';
  }
}
