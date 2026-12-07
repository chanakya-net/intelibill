import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowLeft,
  LucideClock,
  LucideDownload,
  LucideFileCheck,
  LucideInfo,
  LucideLock,
} from '@lucide/angular';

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
import { Gstr1ChecklistComponent } from '../../components/gstr1-checklist/gstr1-checklist.component';
import { Gstr1PeriodBarComponent } from '../../components/gstr1-period-bar/gstr1-period-bar.component';
import { Gstr1SectionTableComponent } from '../../components/gstr1-section-table/gstr1-section-table.component';
import { Gstr1SectionTabsComponent } from '../../components/gstr1-section-tabs/gstr1-section-tabs.component';
import { Gstr1TotalsComponent } from '../../components/gstr1-totals/gstr1-totals.component';
import {
  defaultGstPeriodMonth,
  isValidPeriodMonth,
  normalizeGstr1Slug,
  type GstReturnStatus,
  type Gstr1ExportFormat,
  type Gstr1ReturnSlug,
  type Gstr1SectionId,
} from '../../services/gst-returns.models';
import { GstReturnsFacade } from '../../state/gst-returns.facade';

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
  selector: 'app-gstr1-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    GstReturnFileDialogComponent,
    Gstr1ChecklistComponent,
    Gstr1PeriodBarComponent,
    Gstr1SectionTableComponent,
    Gstr1SectionTabsComponent,
    Gstr1TotalsComponent,
    IbButtonDirective,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowLeft,
    LucideClock,
    LucideDownload,
    LucideFileCheck,
    LucideInfo,
    LucideLock,
    PageSkeletonComponent,
    RouterLink,
    TranslocoPipe,
  ],
  templateUrl: './gstr1-page.component.html',
  styleUrl: './gstr1-page.component.scss',
})
export class Gstr1PageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly facade = inject(GstReturnsFacade);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly localization = inject(LocalizationService);
  private readonly transloco = inject(TranslocoService);

  readonly returnType = signal<Gstr1ReturnSlug>('gstr1');
  readonly period = signal<string>(defaultGstPeriodMonth());
  readonly fileDialogRequested = signal(false);

  readonly summary = this.facade.gstr1Summary;
  readonly activeSection = this.facade.gstr1ActiveSection;
  readonly loading = this.facade.gstr1Loading;
  readonly downloadingFormat = this.facade.gstr1DownloadingFormat;
  readonly backfilling = this.facade.gstr1Backfilling;
  readonly submitting = this.facade.submitting;
  readonly gstr1ErrorKey = this.facade.gstr1ErrorKey;
  readonly periodsErrorKey = this.facade.periodsErrorKey;
  readonly hasBlockingIssues = this.facade.gstr1HasBlockingIssues;
  readonly isOwner = this.permissions.isOwnerOfActiveShop;
  readonly locale = this.localization.currentLanguage;

  readonly filingFrequency = computed(() => this.summary()?.filingFrequency ?? 'Monthly');
  readonly status = computed<GstReturnStatus>(() => this.summary()?.status ?? 'Open');
  readonly statusKey = computed(() => STATUS_KEYS[this.status()]);
  readonly statusTone = computed<IbTagTone>(() => STATUS_TONES[this.status()]);
  readonly returnTypeKey = computed(() =>
    this.returnType() === 'iff' ? 'gstReturns.gstr1.type.iff' : 'gstReturns.gstr1.type.gstr1',
  );
  readonly returnTypeLabel = computed(() => {
    this.locale();
    return this.transloco.translate(this.returnTypeKey());
  });
  readonly periodLabel = computed(() => {
    const locale = this.locale();
    const summary = this.summary();
    const currentPeriod = this.period();
    if (summary?.periodKind === 'Quarter') {
      const quarterNumber = QUARTER_START_TO_INDEX[currentPeriod.slice(5, 7)] ?? 1;
      const fy = fiscalYearOfPeriod(currentPeriod) ?? new Date().getFullYear();
      return this.transloco.translate('gstReturns.quarter', {
        n: quarterNumber,
        fy: formatFiscalYearLabel(fy),
      });
    }
    return formatPeriodMonthLabel(currentPeriod, locale, 'short');
  });

  readonly activeErrorKey = computed(() => this.gstr1ErrorKey() || this.periodsErrorKey());
  readonly isDownloadingJson = computed(() => this.downloadingFormat() === 'json');
  readonly isDownloadingExcel = computed(() => this.downloadingFormat() === 'xlsx');
  readonly isDownloading = computed(() => this.downloadingFormat() !== null);

  readonly canMarkPrepared = computed(
    () =>
      this.isOwner() &&
      !this.loading() &&
      !this.submitting() &&
      this.status() !== 'Filed' &&
      !this.hasBlockingIssues() &&
      Boolean(this.summary()?.figuresHash),
  );

  readonly showMarkPrepared = computed(() => this.isOwner() && this.status() !== 'Filed');
  readonly showMarkFiled = computed(
    () => this.isOwner() && this.status() === 'Prepared' && Boolean(this.summary()?.preparedHash),
  );
  readonly showWorkflowActions = computed(() => this.showMarkPrepared() || this.showMarkFiled());

  readonly markPreparedTitle = computed(() => {
    this.locale();
    if (this.canMarkPrepared() || !this.hasBlockingIssues()) {
      return null;
    }
    return this.transloco.translate('gstReturns.gstr1.actions.markPreparedBlocked');
  });

  readonly fileDialogOpen = computed(
    () => this.fileDialogRequested() && this.status() === 'Prepared',
  );

  constructor() {
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const nextType = normalizeGstr1Slug(params.get('type'));
      const rawPeriod = params.get('period');
      const nextPeriod = isValidPeriodMonth(rawPeriod) ? rawPeriod : defaultGstPeriodMonth();
      this.returnType.set(nextType);
      this.period.set(nextPeriod);
      this.fileDialogRequested.set(false);
      this.facade.loadGstr1Summary(nextType, nextPeriod);
    });
  }

  onReturnTypeChange(type: Gstr1ReturnSlug): void {
    this.navigateWithQuery(type, this.period());
  }

  onPeriodChange(period: string): void {
    this.navigateWithQuery(this.returnType(), period);
  }

  onSectionChange(section: Gstr1SectionId): void {
    this.facade.setGstr1ActiveSection(section);
  }

  onDownload(format: Gstr1ExportFormat): void {
    if (this.isDownloading() || this.loading()) {
      return;
    }
    this.facade.downloadGstr1Export(this.returnType(), this.period(), format);
  }

  onMarkPrepared(): void {
    const hash = this.summary()?.figuresHash;
    if (!this.canMarkPrepared() || !hash) {
      return;
    }
    this.facade.prepareReturn(this.returnType(), this.period(), hash);
  }

  onOpenFileDialog(): void {
    this.facade.clearPeriodsFeedback();
    this.fileDialogRequested.set(true);
  }

  onCloseFileDialog(): void {
    this.fileDialogRequested.set(false);
    this.facade.clearPeriodsFeedback();
  }

  onConfirmFile(payload: GstReturnFileConfirmPayload): void {
    const hash = this.summary()?.preparedHash ?? this.summary()?.figuresHash;
    if (!hash) {
      return;
    }
    this.facade.fileReturn({
      returnType: this.returnType(),
      period: this.period(),
      expectedHash: hash,
      arn: payload.arn,
      filedOn: payload.filedOn,
    });
  }

  onBackfillOutwardLedger(): void {
    this.facade.backfillOutwardLedger(this.returnType(), this.period());
  }

  onRetry(): void {
    this.facade.clearGstr1Error();
    this.facade.loadGstr1Summary(this.returnType(), this.period());
  }

  private navigateWithQuery(type: Gstr1ReturnSlug, period: string): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { type, period },
      queryParamsHandling: 'merge',
    });
  }
}
