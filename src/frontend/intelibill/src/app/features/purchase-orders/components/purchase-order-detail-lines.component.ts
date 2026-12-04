import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { IbDataTableComponent, type IbTableColumn } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { LocaleFormattingService } from '../../../core/i18n/locale-formatting.service';
import type { PurchaseOrderLine } from '../services/purchase-order.service';

@Component({
  selector: 'app-purchase-order-detail-lines',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbDataTableComponent, TranslocoPipe],
  template: `
    <ib-data-table
      [rows]="lines()"
      [columns]="columns()"
      [trackBy]="trackLine"
      [scrollLabel]="'purchaseOrders.title' | transloco"
    />
  `,
})
export class PurchaseOrderDetailLinesComponent {
  readonly lines = input.required<readonly PurchaseOrderLine[]>();
  protected readonly trackLine = (line: PurchaseOrderLine): string => line.lineId;
  private readonly formatting = inject(LocaleFormattingService);
  private readonly columnsByKey: ReadonlyArray<IbTableColumn<PurchaseOrderLine>> = [
    { id: 'description', header: 'lineDescription', cell: (line) => line.description },
    { id: 'expected', header: 'expectedQuantity', align: 'right', cell: (line) => line.expectedQuantity },
    { id: 'received', header: 'receivedQuantity', align: 'right', cell: (line) => line.receivedQuantity ?? 0 },
    {
      id: 'remaining',
      header: 'remainingQuantity',
      align: 'right',
      cell: (line) => line.remainingQuantity ?? line.expectedQuantity,
    },
    { id: 'cost', header: 'unitCost', align: 'right', cell: (line) => this.formatting.formatMoney(line.unitCost) },
    { id: 'total', header: 'lineTotal', align: 'right', cell: (line) => this.formatting.formatMoney(line.lineTotal) },
  ];
  private readonly labels = toSignal(
    inject(TranslocoService).selectTranslate<string[]>(this.columnsByKey.map(({ header }) => `purchaseOrders.${header}`)),
    { initialValue: [] },
  );
  protected readonly columns = computed(() =>
    this.columnsByKey.map((column, index) => ({ ...column, header: this.labels()[index] ?? '' })),
  );
}
