import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbTagComponent, type IbTagTone } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import type {
  Gstr1ChecklistCode,
  Gstr1ChecklistItemDto,
  Gstr1ChecklistSeverity,
} from '../../services/gst-returns.models';

export interface Gstr1ChecklistViewItem {
  readonly code: Gstr1ChecklistCode;
  readonly severityTone: IbTagTone;
  readonly severityKey: string;
  readonly titleKey: string;
  readonly detailKey: string;
  readonly count: number;
  readonly samplesText: string;
  readonly routeLink: string | null;
  readonly routeLabelKey: string | null;
}

const SEVERITY_TONES: Readonly<Record<Gstr1ChecklistSeverity, IbTagTone>> = {
  Blocking: 'danger',
  Warning: 'warn',
  Info: 'info',
};

const SEVERITY_KEYS: Readonly<Record<Gstr1ChecklistSeverity, string>> = {
  Blocking: 'gstReturns.gstr1.checklist.severity.blocking',
  Warning: 'gstReturns.gstr1.checklist.severity.warning',
  Info: 'gstReturns.gstr1.checklist.severity.info',
};

interface ChecklistLinkConfig {
  readonly route: string;
  readonly labelKey: string;
}

const LINK_BY_CODE: Readonly<Partial<Record<Gstr1ChecklistCode, ChecklistLinkConfig>>> = {
  SnapshotlessSales: {
    route: '/sales/offline-reconciliation',
    labelKey: 'gstReturns.gstr1.checklist.links.offlineReconciliation',
  },
  MissingHsn: {
    route: '/inventory',
    labelKey: 'gstReturns.gstr1.checklist.links.inventory',
  },
  NeedsClassReview: {
    route: '/inventory',
    labelKey: 'gstReturns.gstr1.checklist.links.inventory',
  },
  InvalidBuyerGstin: {
    route: '/sales',
    labelKey: 'gstReturns.gstr1.checklist.links.sales',
  },
  GstinChangedInPeriod: {
    route: '/sales',
    labelKey: 'gstReturns.gstr1.checklist.links.sales',
  },
  CreditNoteTimeLimit: {
    route: '/sales',
    labelKey: 'gstReturns.gstr1.checklist.links.sales',
  },
  NumberingGaps: {
    route: '/sales',
    labelKey: 'gstReturns.gstr1.checklist.links.sales',
  },
  PreviousPeriodNotFiled: {
    route: '/reports/gst',
    labelKey: 'gstReturns.gstr1.checklist.links.periods',
  },
  CarriedForward: {
    route: '/sales',
    labelKey: 'gstReturns.gstr1.checklist.links.sales',
  },
  RefusedSupplyTypes: {
    route: '/sales',
    labelKey: 'gstReturns.gstr1.checklist.links.sales',
  },
};

const TITLE_KEY_BY_CODE: Readonly<Record<Gstr1ChecklistCode, string>> = {
  SnapshotlessSales: 'gstReturns.gstr1.checklist.SnapshotlessSales.title',
  MissingHsn: 'gstReturns.gstr1.checklist.MissingHsn.title',
  InvalidBuyerGstin: 'gstReturns.gstr1.checklist.InvalidBuyerGstin.title',
  PeriodNotEnded: 'gstReturns.gstr1.checklist.PeriodNotEnded.title',
  GstinChangedInPeriod: 'gstReturns.gstr1.checklist.GstinChangedInPeriod.title',
  NeedsClassReview: 'gstReturns.gstr1.checklist.NeedsClassReview.title',
  CreditNoteTimeLimit: 'gstReturns.gstr1.checklist.CreditNoteTimeLimit.title',
  NumberingGaps: 'gstReturns.gstr1.checklist.NumberingGaps.title',
  PreviousPeriodNotFiled: 'gstReturns.gstr1.checklist.PreviousPeriodNotFiled.title',
  CarriedForward: 'gstReturns.gstr1.checklist.CarriedForward.title',
  RefusedSupplyTypes: 'gstReturns.gstr1.checklist.RefusedSupplyTypes.title',
  UnprojectedSales: 'gstReturns.gstr1.checklist.UnprojectedSales.title',
};

const DETAIL_KEY_BY_CODE: Readonly<Record<Gstr1ChecklistCode, string>> = {
  SnapshotlessSales: 'gstReturns.gstr1.checklist.SnapshotlessSales.detail',
  MissingHsn: 'gstReturns.gstr1.checklist.MissingHsn.detail',
  InvalidBuyerGstin: 'gstReturns.gstr1.checklist.InvalidBuyerGstin.detail',
  PeriodNotEnded: 'gstReturns.gstr1.checklist.PeriodNotEnded.detail',
  GstinChangedInPeriod: 'gstReturns.gstr1.checklist.GstinChangedInPeriod.detail',
  NeedsClassReview: 'gstReturns.gstr1.checklist.NeedsClassReview.detail',
  CreditNoteTimeLimit: 'gstReturns.gstr1.checklist.CreditNoteTimeLimit.detail',
  NumberingGaps: 'gstReturns.gstr1.checklist.NumberingGaps.detail',
  PreviousPeriodNotFiled: 'gstReturns.gstr1.checklist.PreviousPeriodNotFiled.detail',
  CarriedForward: 'gstReturns.gstr1.checklist.CarriedForward.detail',
  RefusedSupplyTypes: 'gstReturns.gstr1.checklist.RefusedSupplyTypes.detail',
  UnprojectedSales: 'gstReturns.gstr1.checklist.UnprojectedSales.detail',
};

@Component({
  selector: 'app-gstr1-checklist',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IbButtonDirective, IbTagComponent, RouterLink, TranslocoPipe],
  templateUrl: './gstr1-checklist.component.html',
  styleUrl: './gstr1-checklist.component.scss',
})
export class Gstr1ChecklistComponent {
  readonly items = input<readonly Gstr1ChecklistItemDto[]>([]);
  readonly unprojectedSalesCount = input(0);
  readonly isOwner = input(false);
  readonly backfilling = input(false);

  readonly backfillRequested = output<void>();

  readonly showBackfillAction = computed(
    () => this.isOwner() && this.unprojectedSalesCount() > 0,
  );

  readonly viewItems = computed<readonly Gstr1ChecklistViewItem[]>(() =>
    this.items().map((item) => {
      const link = LINK_BY_CODE[item.code];
      return {
        code: item.code,
        severityTone: SEVERITY_TONES[item.severity],
        severityKey: SEVERITY_KEYS[item.severity],
        titleKey: TITLE_KEY_BY_CODE[item.code],
        detailKey: DETAIL_KEY_BY_CODE[item.code],
        count: item.count,
        samplesText: item.samples.slice(0, 5).join(', '),
        routeLink: link?.route ?? null,
        routeLabelKey: link?.labelKey ?? null,
      };
    }),
  );

  onBackfill(): void {
    if (!this.backfilling()) {
      this.backfillRequested.emit();
    }
  }
}
