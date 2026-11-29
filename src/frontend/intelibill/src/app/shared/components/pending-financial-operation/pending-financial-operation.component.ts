import { CurrencyPipe, DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideTriangleAlert } from '@lucide/angular';

import type { FinancialOperationIntent } from '../../../core/services/financial-operation-intent.service';

/**
 * Shows a payment whose outcome is not yet confirmed. It offers only safe actions: a read-only
 * status check and a retry that resends the same frozen payment under the same key.
 */
@Component({
  selector: 'app-pending-financial-operation',
  standalone: true,
  imports: [CurrencyPipe, DatePipe, IbButtonDirective, LucideTriangleAlert, TranslocoPipe],
  templateUrl: './pending-financial-operation.component.html',
  styleUrl: './pending-financial-operation.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PendingFinancialOperationComponent {
  readonly intent = input.required<FinancialOperationIntent<{ readonly amount: number }>>();
  readonly busy = input(false);
  /** Translation key for the latest check result, if any. */
  readonly notice = input<string | null>(null);

  readonly checkStatus = output<void>();
  readonly retry = output<void>();
}
