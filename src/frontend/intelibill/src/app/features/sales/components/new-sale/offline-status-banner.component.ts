import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideAlertTriangle, LucideWifiOff } from '@lucide/angular';

export interface SyncStatus {
  readonly snapshotAgeHours: number | null;
  readonly offlineInvoiceRemaining: number;
  readonly pendingSyncCount: number;
  readonly needsReviewCount: number;
  readonly staleWarningCount: number;
  readonly isSnapshotTooOld: boolean;
  readonly isOfflineEligible: boolean;
}

@Component({
  selector: 'app-offline-status-banner',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CommonModule, LucideAlertTriangle, LucideWifiOff, TranslocoPipe],
  templateUrl: './offline-status-banner.component.html',
  styleUrl: './offline-status-banner.component.scss',
})
export class OfflineStatusBannerComponent {
  @Input() isOffline = false;
  @Input() syncStatus: SyncStatus | null = null;
  /** The device's lease predates offline documents: shown online too, while it can still be fixed. */
  @Input() leaseNeedsRenewal = false;
}
