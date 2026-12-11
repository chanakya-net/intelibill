import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucidePrinter, LucideX } from '@lucide/angular';
import { forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';

import { AuthService } from '../../../core/auth/auth.service';
import { closePrintView, injectScopedPrint } from '../../../core/context/scoped-print';
import { ApiErrorMessageService, type LocalizedError } from '../../../core/i18n/api-error-message.service';
import { LocaleBusinessDatePipe } from '../../../shared/pipes/locale-business-date.pipe';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { type ShopDetails, ShopService } from '../../shops/services/shop.service';
import { type PurchaseOrderDetail, PurchaseOrderService } from '../services/purchase-order.service';
import { UiKitStylesComponent } from '../../../shared/styles/ui-kit/ui-kit-styles.component';

@Component({
  selector: 'app-purchase-order-print-view',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    LocaleBusinessDatePipe,
    LocaleMoneyPipe,
    LocaleInstantPipe,
    CommonModule,
    IbButtonDirective,
    LucidePrinter,
    LucideX,
    TranslocoPipe,
    UiKitStylesComponent,
  ],
  templateUrl: './purchase-order-print-view.component.html',
  styleUrl: './purchase-order-print-view.component.scss',
})
export class PurchaseOrderPrintViewComponent {
  private readonly print = injectScopedPrint();
  private readonly route = inject(ActivatedRoute);
  private readonly purchaseOrderService = inject(PurchaseOrderService);
  private readonly shopService = inject(ShopService);
  private readonly authService = inject(AuthService);
  private readonly apiErrors = inject(ApiErrorMessageService);
  private readonly destroyRef = inject(DestroyRef);

  readonly isLoading = signal(false);
  readonly localizedError = signal<LocalizedError | undefined>(undefined);
  readonly errorMessageKey = signal('');
  readonly order = signal<PurchaseOrderDetail | null>(null);
  readonly shop = signal<ShopDetails | null>(null);

  constructor() {
    this.loadPurchaseOrder();
  }

  onPrintAgain(): void {
    this.print();
  }

  onClose(): void {
    closePrintView('/inventory/purchase-orders');
  }

  private loadPurchaseOrder(): void {
    const purchaseOrderId = this.route.snapshot.paramMap.get('purchaseOrderId');
    const activeShopId = this.authService.session()?.activeShopId;

    if (!purchaseOrderId) {
      this.errorMessageKey.set('purchaseOrders.errors.notFound');
      return;
    }

    this.isLoading.set(true);
    this.errorMessageKey.set('');

    forkJoin({
      order: this.purchaseOrderService.getPurchaseOrderDetail(purchaseOrderId),
      shop: activeShopId
        ? this.shopService.getShopDetails(activeShopId).pipe(catchError(() => of(null)))
        : of(null),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ order, shop }) => {
          this.order.set(order);
          this.shop.set(shop);
          this.isLoading.set(false);
          setTimeout(() => this.print());
        },
        error: (error) => {
          const localized = this.apiErrors.resolve(error, {
            fallbackKey: 'purchaseOrders.errors.unableToPrint',
            codeMap: { 'PurchaseOrder.NotFound': 'purchaseOrders.errors.notFound' },
          });
          this.localizedError.set(localized);
          this.errorMessageKey.set(localized.messageKey);
          this.isLoading.set(false);
        },
      });
  }
}
