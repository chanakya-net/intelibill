import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import type { SupplierReturnDetail } from '../services/supplier-return.models';

@Component({
  selector: 'app-supplier-return-print-view',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CommonModule, TranslocoPipe],
  templateUrl: './supplier-return-print-view.component.html',
  styleUrl: './supplier-return-print-view.component.scss',
})
export class SupplierReturnPrintViewComponent {
  @Input({ required: true }) document!: SupplierReturnDetail;

  get totalAcceptedCredit(): number {
    return this.document.lines.reduce((sum, line) => sum + (line.acceptedAmount ?? 0), 0);
  }
}
