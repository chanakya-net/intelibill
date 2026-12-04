import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideArrowRight,
  LucideCircleCheck,
  LucidePrinter,
  LucideRefreshCw,
} from '@lucide/angular';

import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import type { OfflineQueuedSaleRecord } from '../../services/offline-sale-core.types';
import type {
  OfflineAwaitingIssuerSale,
  OfflineReviewSale,
} from '../../services/offline-sales-queue-sync.service';
import { offlineReviewReasonKey } from '../../utils/offline-sale-sync.mapper';
import type { LoadState, LocalQueueCounts } from './offline-reconciliation-page.types';

@Component({
  selector: 'app-reconciliation-browser-tab',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    IbButtonDirective,
    IbTagComponent,
    LocaleInstantPipe,
    LucideArrowRight,
    LucideCircleCheck,
    LucidePrinter,
    LucideRefreshCw,
    TranslocoPipe,
  ],
  templateUrl: './reconciliation-browser-tab.component.html',
  styleUrl: './reconciliation-browser-tab.component.scss',
})
export class ReconciliationBrowserTabComponent {
  readonly visibleCounts = input.required<LocalQueueCounts>();
  readonly localState = input.required<LoadState>();
  readonly hasLocalRows = input.required<boolean>();
  readonly unsentRows = input.required<readonly OfflineQueuedSaleRecord[]>();
  readonly reviewRows = input.required<readonly OfflineReviewSale[]>();
  readonly awaitingRows = input.required<readonly OfflineAwaitingIssuerSale[]>();
  readonly isOffline = input.required<boolean>();
  readonly retryingIds = input.required<ReadonlySet<string>>();

  readonly retrySale = output<string>();
  readonly openCase = output<string>();

  readonly reviewReasonKey = offlineReviewReasonKey;

  offlinePrintHref(clientSaleId: string): string {
    return `/sales/${encodeURIComponent(clientSaleId)}/print?offline=1`;
  }

  isRetrying(clientSaleId: string): boolean {
    return this.retryingIds().has(clientSaleId);
  }
}
