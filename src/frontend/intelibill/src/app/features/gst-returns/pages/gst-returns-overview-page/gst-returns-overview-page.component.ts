import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  TemplateRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbDataTableComponent,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbSelectComponent,
  IbTagComponent,
  type IbSelectOption,
  type IbTableColumn,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideFileSpreadsheet, LucideRefreshCw } from '@lucide/angular';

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
  readonly filedOnDisplay: string;
  readonly carriedForwardCount: number;
  readonly preparedHash: string | null;
  readonly canOpenGstr1: boolean;
  readonly canMarkFiled: boolean;
  readonly gstr1QueryParams: Readonly<Record<string, string>>;
}

const RETURN_TYPE_KEYS: Readonly<Record<GstReturnType, string>> = {
  Gstr1: 'gstReturns.overview.returnType.gstr1',
  Iff: 'gstReturns.overview.returnType.iff',
  Gstr3b: 'gstReturns.overview.returnType.gstr3b',
};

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
    GstReturnFileDialogComponent,
    IbButtonDirective,
    IbDataTableComponent,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbSelectComponent,
    IbTagComponent,
    LucideRefreshCw,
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

  private readonly statusCellTemplate =
    viewChild<TemplateRef<{ $implicit: OverviewPeriodRow; row: OverviewPeriodRow }>>('statusCell');
  private readonly actionsCellTemplate =
    viewChild<TemplateRef<{ $implicit: OverviewPeriodRow; row: OverviewPeriodRow }>>('actionsCell');

  readonly emptyIcon = LucideFileSpreadsheet.icon;
  readonly selectedFiscalYear = this.facade.selectedFiscalYear;
  readonly overview = this.facade.periodsOverview;
  readonly loading = this.facade.periodsLoading;
  readonly submitting = this.facade.submitting;
  readonly errorKey = this.facade.periodsErrorKey;
  readonly isOwner = this.permissions.isOwnerOfActiveShop;

  readonly filingTarget = signal<OverviewPeriodRow | null>(null);

  readonly isNotApplicable = computed(() => {
    const current = this.overview();
    return !this.loading() && current !== null && !current.applicable;
  });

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

  readonly fiscalYearOptions = computed<readonly IbSelectOption<number>[]>(() => {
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

  readonly tableColumns = computed<readonly IbTableColumn<OverviewPeriodRow>[]>(() => {
    this.localization.currentLanguage();
    return [
      {
        id: 'returnType',
        header: this.transloco.translate('gstReturns.overview.columns.returnType'),
        cell: (row) => row.returnTypeLabel,
      },
      {
        id: 'period',
        header: this.transloco.translate('gstReturns.overview.columns.period'),
        cell: (row) => row.periodLabel,
      },
      {
        id: 'status',
        header: this.transloco.translate('common.status'),
        template: this.statusCellTemplate() ?? undefined,
      },
      {
        id: 'arn',
        header: this.transloco.translate('gstReturns.overview.arn'),
        cell: (row) => row.arnDisplay,
      },
      {
        id: 'filedOn',
        header: this.transloco.translate('gstReturns.overview.filedOn'),
        cell: (row) => row.filedOnDisplay,
      },
      {
        id: 'carriedForward',
        header: this.transloco.translate('gstReturns.overview.carriedForward'),
        align: 'right',
        cell: (row) => row.carriedForwardCount,
      },
      {
        id: 'actions',
        header: this.transloco.translate('common.actions'),
        align: 'right',
        template: this.actionsCellTemplate() ?? undefined,
      },
    ];
  });

  readonly trackPeriodRow = (row: OverviewPeriodRow): string => row.id;

  ngOnInit(): void {
    this.facade.loadPeriods(this.selectedFiscalYear());
  }

  onFiscalYearChange(year: number): void {
    this.filingTarget.set(null);
    this.facade.loadPeriods(year);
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
      filedOnDisplay: this.formatting.formatBusinessDate(item.filedOn),
      carriedForwardCount: item.carriedForwardCount,
      preparedHash: item.preparedHash,
      canOpenGstr1: item.returnType === 'Gstr1' || item.returnType === 'Iff',
      canMarkFiled: owner && item.status === 'Prepared' && Boolean(item.preparedHash),
      gstr1QueryParams: { type: slug, period: item.period },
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
