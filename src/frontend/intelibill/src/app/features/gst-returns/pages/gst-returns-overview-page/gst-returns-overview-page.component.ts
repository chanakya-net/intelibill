import {
  type OnInit,
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbCardComponent,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbKpiStripComponent,
  IbPageHeaderComponent,
  IbTagComponent,
  type IbKpiItem,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideFileSpreadsheet, LucideRefreshCw, LucideUndo2 } from '@lucide/angular';

import { LocaleFormattingService } from '../../../../core/i18n/locale-formatting.service';
import { LocalizationService } from '../../../../core/i18n/localization.service';
import { ShopPermissionsService } from '../../../../core/layout/shop-permissions.service';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import {
  fiscalYearOfPeriod,
  formatFiscalYearLabel,
  formatPeriodMonthLabel,
} from '../../../../shared/utils/period-labels';
import {
  GstReturnFileDialogComponent,
  type GstReturnFileConfirmPayload,
} from '../../components/gst-return-file-dialog/gst-return-file-dialog.component';
import {
  currentIndianFiscalYear,
  toGstReturnSlug,
  type GstReturnPeriodSummaryDto,
  type GstReturnSlug,
  type GstReturnStatus,
  type GstReturnType,
} from '../../services/gst-returns.models';
import { GstReturnsFacade } from '../../state/gst-returns.facade';

export interface OverviewPeriodRow {
  readonly id: string;
  readonly slug: GstReturnSlug;
  readonly returnType: GstReturnType;
  readonly returnTypeLabel: string;
  readonly period: string;
  readonly periodEnd: string;
  readonly periodLabel: string;
  readonly status: GstReturnStatus;
  readonly statusLabel: string;
  readonly statusTone: IbTagTone;
  readonly arnDisplay: string;
  readonly hasArn: boolean;
  readonly filedOnDisplay: string;
  readonly hasFiledOn: boolean;
  readonly carriedForwardCount: number;
  readonly preparedHash: string | null;
  readonly canOpenGstr1: boolean;
  readonly canOpenGstr3b: boolean;
  readonly canMarkFiled: boolean;
  readonly gstr1QueryParams: Readonly<Record<string, string>>;
  readonly gstr3bQueryParams: Readonly<Record<string, string>>;
}

interface FilterOption<T extends string> {
  readonly value: T;
  readonly label: string;
}

const RETURN_TYPE_ORDER: readonly GstReturnType[] = ['Gstr1', 'Iff', 'Gstr3b'];

const RETURN_TYPE_KEYS: Readonly<Record<GstReturnType, string>> = {
  Gstr1: 'gstReturns.overview.returnType.gstr1',
  Iff: 'gstReturns.overview.returnType.iff',
  Gstr3b: 'gstReturns.overview.returnType.gstr3b',
};

const STATUS_LIST: readonly GstReturnStatus[] = ['Open', 'Prepared', 'Filed'];

const STATUS_KEYS: Readonly<Record<GstReturnStatus, string>> = {
  Open: 'gstReturns.overview.status.open',
  Prepared: 'gstReturns.overview.status.prepared',
  Filed: 'gstReturns.overview.status.filed',
};

const STATUS_TONES: Readonly<Record<GstReturnStatus, IbTagTone>> = {
  Open: 'neutral',
  Prepared: 'warn',
  Filed: 'success',
};

const QUARTER_START_TO_INDEX: Readonly<Record<string, number>> = {
  '04': 1,
  '07': 2,
  '10': 3,
  '01': 4,
};

@Component({
  selector: 'app-gst-returns-overview-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    FormsModule,
    GstReturnFileDialogComponent,
    IbButtonDirective,
    IbCardComponent,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbKpiStripComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideRefreshCw,
    LucideUndo2,
    PageSkeletonComponent,
    RouterLink,
    TranslocoPipe,
  ],
  templateUrl: './gst-returns-overview-page.component.html',
  styleUrl: './gst-returns-overview-page.component.scss',
})
export class GstReturnsOverviewPageComponent implements OnInit {
  private readonly facade = inject(GstReturnsFacade);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly formatting = inject(LocaleFormattingService);
  private readonly localization = inject(LocalizationService);
  private readonly transloco = inject(TranslocoService);

  readonly emptyIcon = LucideFileSpreadsheet.icon;
  readonly selectedFiscalYear = this.facade.selectedFiscalYear;
  readonly overview = this.facade.periodsOverview;
  readonly loading = this.facade.periodsLoading;
  readonly submitting = this.facade.submitting;
  readonly errorKey = this.facade.periodsErrorKey;
  readonly isOwner = this.permissions.isOwnerOfActiveShop;

  readonly filingTarget = signal<OverviewPeriodRow | null>(null);
  readonly returnTypeFilter = signal<GstReturnType | ''>('');
  readonly statusFilter = signal<GstReturnStatus | ''>('');

  readonly fiscalYearLabel = computed(() => formatFiscalYearLabel(this.selectedFiscalYear()));

  readonly isNotApplicable = computed(() => {
    const current = this.overview();
    return !this.loading() && current !== null && !current.applicable;
  });

  readonly hasActiveFilters = computed(() =>
    Boolean(this.returnTypeFilter() || this.statusFilter()),
  );

  readonly fileDialogOpen = computed(() => {
    const target = this.filingTarget();
    if (!target) {
      return false;
    }
    const latest = this.facade
      .periods()
      .find((item) => item.returnType === target.returnType && item.period === target.period);
    return latest ? latest.status !== 'Filed' : true;
  });

  readonly fiscalYearOptions = computed(() => {
    const baseYear = currentIndianFiscalYear();
    const years = [baseYear - 2, baseYear - 1, baseYear, baseYear + 1];
    return years.map((year) => ({
      value: year,
      label: formatFiscalYearLabel(year),
    }));
  });

  readonly tableRows = computed<readonly OverviewPeriodRow[]>(() => {
    const locale = this.localization.currentLanguage();
    const owner = this.isOwner();
    return this.facade.periods().map((item) => this.mapRow(item, locale, owner));
  });

  readonly returnTypeOptions = computed<readonly FilterOption<GstReturnType>[]>(() => {
    this.localization.currentLanguage();
    const present = new Set(this.tableRows().map((row) => row.returnType));
    const types = present.size > 0
      ? RETURN_TYPE_ORDER.filter((type) => present.has(type))
      : (['Gstr1', 'Gstr3b'] as const);
    return types.map((value) => ({
      value,
      label: this.transloco.translate(RETURN_TYPE_KEYS[value]),
    }));
  });

  readonly statusOptions = computed<readonly FilterOption<GstReturnStatus>[]>(() => {
    this.localization.currentLanguage();
    return STATUS_LIST.map((value) => ({
      value,
      label: this.transloco.translate(STATUS_KEYS[value]),
    }));
  });

  readonly filteredRows = computed<readonly OverviewPeriodRow[]>(() => {
    const typeFilter = this.returnTypeFilter();
    const statusFilter = this.statusFilter();
    return this.tableRows().filter((row) => {
      if (typeFilter && row.returnType !== typeFilter) {
        return false;
      }
      if (statusFilter && row.status !== statusFilter) {
        return false;
      }
      return true;
    });
  });

  readonly kpiItems = computed<readonly IbKpiItem[]>(() => {
    this.localization.currentLanguage();
    const rows = this.tableRows();
    let openCount = 0;
    let preparedCount = 0;
    let filedCount = 0;
    for (const row of rows) {
      if (row.status === 'Filed') {
        filedCount += 1;
      } else if (row.status === 'Prepared') {
        preparedCount += 1;
      } else {
        openCount += 1;
      }
    }
    return [
      {
        id: 'total',
        label: this.transloco.translate('gstReturns.overview.totalReturns'),
        value: String(rows.length),
        tone: 'primary',
      },
      {
        id: 'open',
        label: this.transloco.translate('gstReturns.overview.status.open'),
        value: String(openCount),
        tone: 'neutral',
      },
      {
        id: 'prepared',
        label: this.transloco.translate('gstReturns.overview.status.prepared'),
        value: String(preparedCount),
        tone: preparedCount > 0 ? 'warn' : 'neutral',
      },
      {
        id: 'filed',
        label: this.transloco.translate('gstReturns.overview.status.filed'),
        value: String(filedCount),
        tone: 'success',
      },
    ];
  });

  ngOnInit(): void {
    this.facade.loadPeriods(this.selectedFiscalYear());
  }

  onFiscalYearChange(year: number): void {
    this.filingTarget.set(null);
    this.returnTypeFilter.set('');
    this.statusFilter.set('');
    this.facade.loadPeriods(year);
  }

  setReturnTypeFilter(value: GstReturnType | ''): void {
    this.returnTypeFilter.set(value);
  }

  setStatusFilter(value: GstReturnStatus | ''): void {
    this.statusFilter.set(value);
  }

  clearFilters(): void {
    this.returnTypeFilter.set('');
    this.statusFilter.set('');
  }

  onRefresh(): void {
    this.facade.loadPeriods(this.selectedFiscalYear());
  }

  onOpenFileDialog(row: OverviewPeriodRow): void {
    this.facade.clearPeriodsFeedback();
    this.filingTarget.set(row);
  }

  onCloseFileDialog(): void {
    this.filingTarget.set(null);
    this.facade.clearPeriodsFeedback();
  }

  onConfirmFile(payload: GstReturnFileConfirmPayload): void {
    const target = this.filingTarget();
    if (!target || !target.preparedHash) {
      return;
    }
    this.facade.fileReturn({
      returnType: target.slug,
      period: target.period,
      expectedHash: target.preparedHash,
      arn: payload.arn,
      filedOn: payload.filedOn,
    });
  }

  private mapRow(
    item: GstReturnPeriodSummaryDto,
    locale: string,
    owner: boolean,
  ): OverviewPeriodRow {
    const slug = toGstReturnSlug(item.returnType);
    const filedOnDisplay = this.formatting.formatBusinessDate(item.filedOn);
    return {
      id: `${item.returnType}:${item.period}`,
      slug,
      returnType: item.returnType,
      returnTypeLabel: this.transloco.translate(RETURN_TYPE_KEYS[item.returnType]),
      period: item.period,
      periodEnd: item.periodEnd,
      periodLabel: this.formatPeriodLabel(item, locale),
      status: item.status,
      statusLabel: this.transloco.translate(STATUS_KEYS[item.status]),
      statusTone: STATUS_TONES[item.status],
      arnDisplay: item.arn ?? '—',
      hasArn: Boolean(item.arn),
      filedOnDisplay,
      hasFiledOn: Boolean(item.filedOn),
      carriedForwardCount: item.carriedForwardCount,
      preparedHash: item.preparedHash,
      canOpenGstr1: item.returnType === 'Gstr1' || item.returnType === 'Iff',
      canOpenGstr3b: item.returnType === 'Gstr3b',
      canMarkFiled: owner && item.status === 'Prepared' && Boolean(item.preparedHash),
      gstr1QueryParams: { type: slug, period: item.period },
      gstr3bQueryParams: { period: item.period },
    };
  }

  private formatPeriodLabel(item: GstReturnPeriodSummaryDto, locale: string): string {
    if (item.periodKind === 'Quarter') {
      const monthPart = item.period.slice(5, 7);
      const quarterNumber = QUARTER_START_TO_INDEX[monthPart] ?? 1;
      const fy = fiscalYearOfPeriod(item.period) ?? this.selectedFiscalYear();
      return this.transloco.translate('gstReturns.quarter', {
        n: quarterNumber,
        fy: formatFiscalYearLabel(fy),
      });
    }
    return formatPeriodMonthLabel(item.period, locale, 'short');
  }
}
