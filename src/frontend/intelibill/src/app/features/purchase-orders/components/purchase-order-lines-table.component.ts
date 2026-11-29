import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideTrash } from '@lucide/angular';
import { TableModule } from 'primeng/table';

import type { CreatePurchaseOrderLineRequest } from '../services/purchase-order.service';

@Component({
  selector: 'app-purchase-order-lines-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CommonModule, TranslocoPipe, IbButtonDirective, LucideTrash, TableModule],
  templateUrl: './purchase-order-lines-table.component.html',
  styleUrl: './purchase-order-lines-table.component.scss',
})
export class PurchaseOrderLinesTableComponent {
  @Input({ required: true }) lines: readonly CreatePurchaseOrderLineRequest[] = [];
  @Output() readonly removeLine = new EventEmitter<string>();

  protected get mutableLines(): CreatePurchaseOrderLineRequest[] {
    return [...this.lines];
  }
}
