import {
  ChangeDetectionStrategy,
  Component,
  computed,
  input,
  output,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbTagComponent, type IbTagTone } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideAlertOctagon,
  LucideAlertTriangle,
  LucideArrowUpRight,
  LucideCheckCircle2,
  LucideChevronDown,
  LucideInfo,
  LucideRefreshCw,
} from '@lucide/angular';
import {
  BrnCollapsible,
  BrnCollapsibleContent,
  BrnCollapsibleTrigger,
} from '@spartan-ng/brain/collapsible';

import type {
  Gstr1ChecklistCode,
  Gstr1ChecklistItemDto,
  Gstr1ChecklistSeverity,
} from '../../services/gst-returns.models';

export interface Gstr1ChecklistViewItem {
  readonly code: Gstr1ChecklistCode;
  readonly severity: Gstr1ChecklistSeverity;
  readonly severityTone: IbTagTone;
  readonly severityKey: string;
  readonly titleKey: string;
  readonly detailKey: string;
  readonly count: number;
  readonly showCount: boolean;
  readonly samples: readonly string[];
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

const PERIOD_LEVEL_CODES: ReadonlySet<Gstr1ChecklistCode> = new Set([
  'PeriodNotEnded',
  'PreviousPeriodNotFiled',
]);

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
  imports: [
    BrnCollapsible,
    BrnCollapsibleContent,
    BrnCollapsibleTrigger,
    IbButtonDirective,
    IbTagComponent,
    LucideAlertOctagon,
    LucideAlertTriangle,
    LucideArrowUpRight,
    LucideCheckCircle2,
    LucideChevronDown,
    LucideInfo,
    LucideRefreshCw,
    RouterLink,
    TranslocoPipe,
  ],
  templateUrl: './gstr1-checklist.component.html',
  styleUrl: './gstr1-checklist.component.scss',
})
export class Gstr1ChecklistComponent {
  readonly items = input<readonly Gstr1ChecklistItemDto[]>([]);
  readonly unprojectedSalesCount = input(0);
  readonly isOwner = input(false);
  readonly backfilling = input(false);

  readonly backfillRequested = output<void>();

  readonly expanded = signal(true);

  readonly showBackfillAction = computed(
    () => this.isOwner() && this.unprojectedSalesCount() > 0,
  );

  readonly viewItems = computed<readonly Gstr1ChecklistViewItem[]>(() =>
    this.items().map((item) => {
      const link = LINK_BY_CODE[item.code];
      return {
        code: item.code,
        severity: item.severity,
        severityTone: SEVERITY_TONES[item.severity],
        severityKey: SEVERITY_KEYS[item.severity],
        titleKey: TITLE_KEY_BY_CODE[item.code],
        detailKey: DETAIL_KEY_BY_CODE[item.code],
        count: item.count,
        showCount: item.count > 0 && !PERIOD_LEVEL_CODES.has(item.code),
        samples: item.samples.slice(0, 5),
        routeLink: link?.route ?? null,
        routeLabelKey: link?.labelKey ?? null,
      };
    }),
  );

  readonly blockingCount = computed(
    () => this.items().filter((item) => item.severity === 'Blocking').length,
  );
  readonly warningCount = computed(
    () => this.items().filter((item) => item.severity === 'Warning').length,
  );
  readonly infoCount = computed(
    () => this.items().filter((item) => item.severity === 'Info').length,
  );

  readonly overallState = computed<'clear' | 'blocking' | 'warning' | 'info'>(() => {
    if (this.blockingCount() > 0) {
      return 'blocking';
    }
    if (this.warningCount() > 0) {
      return 'warning';
    }
    if (this.infoCount() > 0) {
      return 'info';
    }
    return 'clear';
  });

  readonly toggleLabelKey = computed(() =>
    this.expanded()
      ? 'gstReturns.gstr1.checklist.hideDetails'
      : 'gstReturns.gstr1.checklist.showDetails',
  );

  onToggleExpanded(): void {
    this.expanded.update((open) => !open);
  }

  onBackfill(): void {
    if (!this.backfilling()) {
      this.backfillRequested.emit();
    }
  }
}
