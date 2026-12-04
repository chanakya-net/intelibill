import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';

import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import type { LicenceHistoryReview } from '../../services/offline-reconciliation.models';
import {
  licenceHistoryFieldKey,
  licenceHistoryReasonKey,
  licenceHistorySubreasonKey,
} from './offline-reconciliation-page.messages';

@Component({
  selector: 'app-reconciliation-licence-history',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbButtonDirective, LocaleInstantPipe, LucideRefreshCw, TranslocoPipe],
  templateUrl: './reconciliation-licence-history.component.html',
  styleUrl: './reconciliation-licence-history.component.scss',
})
export class ReconciliationLicenceHistoryComponent {
  readonly licenceHistory = input.required<LicenceHistoryReview>();
  readonly isOffline = input.required<boolean>();
  readonly loading = input.required<boolean>();

  readonly reloadCase = output<void>();

  readonly licenceHistoryFieldKey = licenceHistoryFieldKey;
  readonly licenceHistoryReasonKey = licenceHistoryReasonKey;
  readonly licenceHistorySubreasonKey = licenceHistorySubreasonKey;
}
