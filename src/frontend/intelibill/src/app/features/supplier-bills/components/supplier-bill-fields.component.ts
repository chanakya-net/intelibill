import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { SupplierBillListItem } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { GST_STATE_OPTIONS } from '../../../shared/gst/gst-state-codes';
import { SUPPLIER_BILL_DOCUMENT_TYPES, type BillEntryHeader } from '../services/supplier-bill-entry';
import type { BillSupplierOption } from '../services/supplier-bill.service';

@Component({
  selector: 'app-supplier-bill-fields',
  imports: [FormsModule, IbButtonDirective, TranslocoPipe],
  templateUrl: './supplier-bill-fields.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierBillFieldsComponent {
  readonly entry = input.required<BillEntryHeader>();
  readonly suppliers = input.required<readonly BillSupplierOption[]>();
  readonly invoices = input.required<readonly SupplierBillListItem[]>();
  readonly hasMoreInvoices = input(false);
  readonly invoicesBusy = input(false);
  readonly invoicesError = input('');
  readonly disabled = input(false);
  readonly changed = output<Partial<BillEntryHeader>>();
  readonly moreInvoices = output<void>();
  readonly retryInvoices = output<void>();

  protected readonly states = GST_STATE_OPTIONS;
  protected readonly types = SUPPLIER_BILL_DOCUMENT_TYPES;
  protected readonly isAdjustment = computed(() => this.entry().documentType !== 'Invoice');

  protected changeType(documentType: BillEntryHeader['documentType']): void {
    this.changed.emit({ documentType, originalBillId: null });
  }
}
