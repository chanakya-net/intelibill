import { ChangeDetectionStrategy, Component, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IbButtonDirective, IbErrorBannerComponent, IbPageHeaderComponent, IbSelectComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { Actions, ofType } from '@ngrx/effects';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { ShopPermissionsService } from '../../../core/layout/shop-permissions.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import { formatFiscalYearLabel, formatPeriodMonthLabel } from '../../../shared/utils/period-labels';
import {
  GstReturnFileDialogComponent,
  type GstReturnFileConfirmPayload,
} from '../components/gst-return-file-dialog/gst-return-file-dialog.component';
import { currentIndianFiscalYear, formatHashPrefix, type GstReturnPeriodSummaryDto } from '../services/gst-returns.models';
import { GstReturnsActions } from '../state/gst-returns.actions';
import { GstReturnsFacade } from '../state/gst-returns.facade';
import { Gstr3bAdjustmentDialogComponent, type Gstr3bAdjustmentSubmit } from './gstr3b-adjustment-dialog.component';
import { Gstr3bFiguresComponent } from './gstr3b-figures.component';
import { Gstr3bFacade } from './gstr3b.facade';
import type { Gstr3bAdjustment, Gstr3bAmounts, Gstr3bExportFormat, Gstr3bReclaim, Gstr3bRow } from './gstr3b.models';
import { fiscalYearOfGstr3bPeriod, toGstr3bPeriod } from './gstr3b.state';

@Component({
  selector: 'app-gstr3b-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    GstReturnFileDialogComponent, Gstr3bAdjustmentDialogComponent, Gstr3bFiguresComponent, IbButtonDirective,
    IbErrorBannerComponent, IbPageHeaderComponent, IbSelectComponent, IbTagComponent, PageSkeletonComponent, RouterLink, TranslocoPipe,
  ],
  templateUrl: './gstr3b-page.component.html',
  styleUrl: './gstr3b-page.component.scss',
})
export class Gstr3bPageComponent {
  private readonly periodsFacade = inject(GstReturnsFacade);
  protected readonly worksheetFacade = inject(Gstr3bFacade);
  private readonly shop = inject(ShopContextService);
  private readonly language = inject(LocalizationService).currentLanguage;
  private readonly transloco = inject(TranslocoService);
  private readonly query = toSignal(inject(ActivatedRoute).queryParamMap);
  private readonly transition = toSignal(inject(Actions).pipe(
    ofType(GstReturnsActions.prepareReturnSucceeded, GstReturnsActions.fileReturnSucceeded),
  ));
  protected readonly isOwner = inject(ShopPermissionsService).isOwnerOfActiveShop;

  protected readonly state = this.worksheetFacade.state;
  protected readonly listLoading = this.periodsFacade.periodsLoading;
  protected readonly transitionError = this.periodsFacade.periodsErrorKey;
  protected readonly transitioning = this.periodsFacade.submitting;
  protected readonly fileDialogOpen = signal(false);
  protected readonly adjustmentAmounts = signal<Gstr3bAmounts | null>(null);
  protected readonly adjustment = signal<Gstr3bRow | Gstr3bAdjustment | null>(null);

  private readonly requestedPeriod = computed(() => this.query()?.get('period') ?? '');
  protected readonly fiscalYear = linkedSignal(() => {
    const year = Number(this.query()?.get('fy'));
    return year >= 2017 && year <= currentIndianFiscalYear() + 1
      ? year
      : fiscalYearOfGstr3bPeriod(this.requestedPeriod()) ?? currentIndianFiscalYear();
  });
  protected readonly fiscalYears = computed(() => {
    const current = currentIndianFiscalYear();
    return Array.from({ length: current - 2017 + 2 }, (_, offset) => {
      const year = current + 1 - offset;
      return { value: year, label: formatFiscalYearLabel(year) };
    });
  });
  protected readonly overview = computed(() => {
    const overview = this.periodsFacade.periodsOverview();
    return overview?.fiscalYear === this.fiscalYear() ? overview : null;
  });
  private readonly periods = computed(() => (this.overview()?.periods ?? [])
    .filter((period) => period.returnType === 'Gstr3b')
    .sort((left, right) => right.periodStart.localeCompare(left.periodStart)));
  protected readonly periodOptions = computed(() => this.periods().map((period) => ({
    label: this.periodLabel(period),
    value: period.period,
  })));
  private readonly selectedPeriod = signal<string | null>(null);
  protected readonly selected = computed(() => {
    const periods = this.periods();
    const requested = this.selectedPeriod() ?? this.requestedPeriod();
    const now = formatLocalIsoDate(new Date());
    return periods.find((item) => item.period === requested || toGstr3bPeriod(item) === requested)
      ?? periods.find((item) => item.periodStart <= now)
      ?? periods[0]
      ?? null;
  });
  protected readonly selectionLabel = computed(() => {
    const selected = this.selected();
    return selected ? this.periodLabel(selected) : '';
  });
  protected readonly worksheet = computed(() => {
    const state = this.state();
    const selected = this.selected();
    return selected && state.period === toGstr3bPeriod(selected) ? state.worksheet : null;
  });
  protected readonly figures = computed(() => {
    const worksheet = this.worksheet();
    if (this.state().view === 'filed') return worksheet?.filed ?? null;
    if (this.state().view === 'prepared') return worksheet?.prepared ?? null;
    return worksheet?.current ?? null;
  });
  protected readonly busy = computed(() => this.state().loading || !!this.state().operationId || this.transitioning());
  protected readonly editable = computed(() => {
    const worksheet = this.worksheet();
    return !!worksheet && worksheet.status !== 'Filed' && this.state().view === 'current';
  });
  protected readonly hash = computed(() => formatHashPrefix(this.figures()?.figuresHash));

  constructor() {
    effect(() => {
      const fiscalYear = this.fiscalYear();
      const scope = this.shop.scope();
      if (!scope?.shopId || this.shop.dataRestricted()) return;
      untracked(() => this.periodsFacade.loadPeriods(fiscalYear));
    });
    effect(() => {
      const period = this.selected();
      const scope = this.shop.scope();
      if (!scope?.shopId || this.shop.dataRestricted()) return;
      untracked(() => this.openPeriod(period));
    });
    effect(() => {
      const success = this.transition();
      if (success?.detail.returnType !== 'Gstr3b') return;
      const selected = untracked(this.selected);
      if (success.detail.period !== selected?.period) return;
      this.fileDialogOpen.set(false);
      void this.worksheetFacade.load(toGstr3bPeriod(selected));
    });
  }

  protected changeFiscalYear(value: unknown): void {
    if (typeof value !== 'number') return;
    this.selectedPeriod.set(null);
    this.fiscalYear.set(value);
  }

  protected changePeriod(value: unknown): void {
    const selected = this.periods().find((item) => item.period === value);
    if (selected) this.selectedPeriod.set(selected.period);
  }

  protected refresh(): void {
    const period = this.selected();
    if (period) void this.worksheetFacade.load(toGstr3bPeriod(period));
    else this.periodsFacade.loadPeriods(this.fiscalYear());
  }

  protected prepare(): void {
    const period = this.selected()?.period;
    const worksheet = this.worksheet();
    if (!period || !this.isOwner() || this.busy() || !worksheet?.canPrepare) return;
    this.periodsFacade.prepareReturn('gstr3b', period, worksheet.current.figuresHash);
  }

  protected openFiling(): void {
    this.periodsFacade.clearPeriodsFeedback();
    this.fileDialogOpen.set(true);
  }

  protected closeFiling(): void {
    this.fileDialogOpen.set(false);
    this.periodsFacade.clearPeriodsFeedback();
  }

  protected confirmFiling(payload: GstReturnFileConfirmPayload): void {
    const period = this.selected()?.period;
    const worksheet = this.worksheet();
    if (!period || !this.isOwner() || this.busy() || !worksheet?.canFile || !worksheet.preparedHash) return;
    this.periodsFacade.fileReturn({ returnType: 'gstr3b', period, expectedHash: worksheet.preparedHash, ...payload });
  }

  protected download(format: Gstr3bExportFormat): void {
    void this.worksheetFacade.download(format);
  }

  protected showAdjustment(target: Gstr3bRow | Gstr3bAdjustment | null): void {
    this.worksheetFacade.clearOperationError();
    this.adjustmentAmounts.set(null);
    this.adjustment.set(target);
  }

  protected addReclaim(suggestion: Gstr3bReclaim): void {
    const row = this.figures()?.rows.find((item) => item.code === 'R4A5' && item.allowedBases.includes('Reclaim'));
    if (!row) return;
    this.showAdjustment(row);
    this.adjustmentAmounts.set(suggestion.amounts);
  }

  protected async saveAdjustment(submit: Gstr3bAdjustmentSubmit): Promise<void> {
    if (!this.editable() || this.busy()) return;
    const saved = submit.kind === 'record'
      ? await this.worksheetFacade.record(submit.operationId, submit.adjustment)
      : await this.worksheetFacade.reverse(submit.operationId, submit.id, submit.reason);
    if (saved) this.showAdjustment(null);
  }

  private openPeriod(period: GstReturnPeriodSummaryDto | null): void {
    this.fileDialogOpen.set(false);
    this.adjustment.set(null);
    if (!period) this.worksheetFacade.reset();
    else void this.worksheetFacade.load(toGstr3bPeriod(period));
  }

  private periodLabel(period: GstReturnPeriodSummaryDto): string {
    const language = this.language();
    const start = formatPeriodMonthLabel(period.period, language);
    if (period.periodKind === 'Month') return start;
    const end = formatPeriodMonthLabel(period.periodEnd.slice(0, 7), language);
    return this.transloco.translate('gstReturns.gstr3b.quarterRange', { start, end });
  }
}
