import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import type { OfflineSubmission } from '../../services/offline-reconciliation.models';
import { paymentMethodLabelKey } from './offline-reconciliation-page.messages';

@Component({
  selector: 'app-reconciliation-case-invoice-tab',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DecimalPipe, LocaleInstantPipe, LocaleMoneyPipe, TranslocoPipe],
  templateUrl: './reconciliation-case-invoice-tab.component.html',
  styleUrl: './reconciliation-case-invoice-tab.component.scss',
})
export class ReconciliationCaseInvoiceTabComponent {
  readonly submission = input<OfflineSubmission | null>(null);
  readonly paymentMethodLabelKey = paymentMethodLabelKey;
}
