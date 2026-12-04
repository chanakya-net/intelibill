import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IbButtonDirective, IbTagComponent, type IbTagTone } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideAlertTriangle,
  LucideArrowRight,
  LucideCheck,
  LucideCircleCheck,
  LucideDownload,
  LucidePrinter,
  LucideUpload,
} from '@lucide/angular';

import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import type { RecoverySubmissionResult } from '../../services/offline-reconciliation.models';
import type { DeviceHandoffAssessment } from '../../utils/offline-device-handoff';
import {
  reconciliationErrorKey,
  recoveryStatusLabelKey,
  recoveryStatusSeverity,
} from './offline-reconciliation-page.messages';
import type { SupportExportRecord } from './offline-reconciliation-page.types';

@Component({
  selector: 'app-reconciliation-recovery-tab',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    IbButtonDirective,
    IbTagComponent,
    LocaleInstantPipe,
    LucideAlertTriangle,
    LucideArrowRight,
    LucideCheck,
    LucideCircleCheck,
    LucideDownload,
    LucidePrinter,
    LucideUpload,
    TranslocoPipe,
  ],
  templateUrl: './reconciliation-recovery-tab.component.html',
  styleUrl: './reconciliation-recovery-tab.component.scss',
})
export class ReconciliationRecoveryTabComponent {
  readonly handoff = input.required<DeviceHandoffAssessment>();
  readonly lastExport = input<SupportExportRecord | null>(null);
  readonly pendingExport = input<SupportExportRecord | null>(null);
  readonly exporting = input.required<boolean>();
  readonly exportErrorKey = input<string | null>(null);
  readonly canRecover = input.required<boolean>();
  readonly isOffline = input.required<boolean>();
  readonly importFile = input<{ readonly name: string; readonly text: string } | null>(null);
  readonly importing = input.required<boolean>();
  readonly importErrorKey = input<string | null>(null);
  readonly importResults = input<RecoverySubmissionResult | null>(null);

  readonly exportBundle = output<void>();
  readonly confirmExportSaved = output<void>();
  readonly discardPendingExport = output<void>();
  readonly importFileSelected = output<Event>();
  readonly submitImport = output<void>();
  readonly openCase = output<string>();

  readonly recoveryStatusLabelKey = recoveryStatusLabelKey;
  readonly recoveryStatusSeverity = recoveryStatusSeverity;
  readonly reconciliationErrorKey = reconciliationErrorKey;

  tagTone(severity: 'success' | 'info' | 'warn' | 'danger' | 'secondary'): IbTagTone {
    return severity === 'secondary' ? 'neutral' : severity;
  }

  salePrintHref(saleId: string): string {
    return `/sales/${encodeURIComponent(saleId)}/print`;
  }
}
