import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import type { PurchaseOrderReceipt } from '../services/purchase-order.service';

@Component({
  selector: 'app-purchase-order-receipt-history',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    RouterLink,
    TranslocoPipe,
    LocaleMoneyPipe,
    LocaleInstantPipe,
    IbTagComponent,
  ],
  templateUrl: './purchase-order-receipt-history.component.html',
  styleUrl: './purchase-order-receipt-history.component.scss',
})
export class PurchaseOrderReceiptHistoryComponent {
  readonly receipts = input<readonly PurchaseOrderReceipt[]>([]);
  readonly billSupplierId = input<string | null>(null);

  protected readonly rows = computed(() => this.receipts().map((receipt) => ({
    ...receipt,
    receiptLotIds: receipt.lines.map((line) => line.receiptValueId).filter(Boolean).join(','),
    billLotIds: receipt.lines.filter((line) => !line.batchVoided && !line.supplierBillId)
      .map((line) => line.receiptValueId).filter(Boolean).join(','),
  })));
}
