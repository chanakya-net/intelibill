import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { TableModule } from 'primeng/table';

import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { PurchaseOrderReceipt } from '../services/purchase-order.service';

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
    TableModule,
  ],
  templateUrl: './purchase-order-receipt-history.component.html',
  styleUrl: './purchase-order-receipt-history.component.scss',
})
export class PurchaseOrderReceiptHistoryComponent {
  @Input() receipts: readonly PurchaseOrderReceipt[] = [];

  receiptIds(receipt: PurchaseOrderReceipt): string {
    return receipt.lines
      .map((line) => line.receiptValueId)
      .filter(Boolean)
      .join(',');
  }
}
