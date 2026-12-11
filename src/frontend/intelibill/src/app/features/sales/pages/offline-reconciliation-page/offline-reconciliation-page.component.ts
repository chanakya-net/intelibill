/* eslint-disable max-lines -- Review and export must invalidate together on a shop or account change. */
import { BreakpointObserver } from '@angular/cdk/layout';
import { CommonModule, formatNumber } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  LOCALE_ID,
  afterNextRender,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { map } from 'rxjs';
import {
  IbButtonDirective,
  IbDialogComponent,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbPaginationComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideAlertTriangle,
  LucideCheck,
  LucideChevronLeft,
  LucideChevronRight,
  LucideInbox,
  LucideMonitor,
  LucidePrinter,
  LucideRefreshCw,
  LucideSearch,
  LucideShieldCheck,
  LucideWifiOff,
  LucideX,
} from '@lucide/angular';

import { AuthService } from '../../../../core/auth/auth.service';
import { ShopContextService } from '../../../../core/context/shop-context.service';
import type { ShopScope } from '../../../../core/context/shop-scope';
import { LocaleFormattingService } from '../../../../core/i18n/locale-formatting.service';
import { ShopPermissionsService } from '../../../../core/layout/shop-permissions.service';
import { NetworkStatusService } from '../../../../core/services/network-status.service';
import { OfflineSalesDeviceSettingsStorage } from '../../../../core/storage/offline-sales-device-settings.storage';
import { LocaleInstantPipe } from '../../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import { BlobDownloadService } from '../../../../shared/utils/blob-download.service';
import { TillPendingActionsComponent } from '../../../tills/components/till-pending-actions.component';
import type { TenderMethod } from '../../../tills/services/till.models';
import type {
  ReconciliationAction,
  ReconciliationCase,
  ReconciliationCasePage,
  ReconciliationLinkCandidate,
  ReconciliationPerson,
  ReconciliationStatusFilter,
  RecoverySubmissionResult,
  ResolveReconciliationCaseRequest,
} from '../../services/offline-reconciliation.models';
import { OfflineReconciliationService } from '../../services/offline-reconciliation.service';
import { OfflineSalesQueueIndexedDbService } from '../../services/offline-sales-queue-indexeddb.service';
import { OfflineSalesQueueSyncService } from '../../services/offline-sales-queue-sync.service';
import { assessDeviceHandoff } from '../../utils/offline-device-handoff';
import { buildSupportBundle } from '../../utils/offline-recovery-bundle';
import { isSubmittableBy, offlineReviewReasonKey } from '../../utils/offline-sale-sync.mapper';
import {
  BUNDLE_TOO_LARGE_KEY,
  CASE_CHANGED_KEY,
  GENERIC_ERROR_KEY,
  LINKED_OPERATION_ACTIONS,
  NETWORK_ERROR_KEY,
  RESOLVE_REASON_MAX_LENGTH,
  STATUS_FILTER_OPTIONS,
  actionLabelKey,
  caseStatusLabelKey,
  caseStatusSeverity,
  isUncertainFailure,
  issueTypeLabelKey,
  reconciliationErrorKey,
  serverErrorCode,
} from './offline-reconciliation-page.messages';
import type {
  CaseDetailTab,
  ConsoleMessage,
  LoadState,
  PendingSubmission,
  ReconciliationTab,
  SupportExportRecord,
} from './offline-reconciliation-page.types';
import { ReconciliationBrowserTabComponent } from './reconciliation-browser-tab.component';
import { ReconciliationCaseAuditTabComponent } from './reconciliation-case-audit-tab.component';
import { ReconciliationCaseInvoiceTabComponent } from './reconciliation-case-invoice-tab.component';
import { ReconciliationLicenceHistoryComponent } from './reconciliation-licence-history.component';
import { ReconciliationRecoveryTabComponent } from './reconciliation-recovery-tab.component';

const PAGE_SIZE = 20;
const MAX_BUNDLE_BYTES = 2 * 1024 * 1024;
const LAST_EXPORT_KEY_PREFIX = 'intelibill.offlineSales.lastSupportExport.v1';
const UNSENT_STATUSES = new Set(['Pending', 'Syncing', 'Failed']);
/** Which candidates each link action may name. */
const CANDIDATE_KIND: Readonly<
  Partial<Record<ReconciliationAction, ReconciliationLinkCandidate['kind']>>
> = {
  LinkStockCorrection: 'Adjustment',
  LinkExistingSale: 'Sale',
};

/**
 * The offline reconciliation console. Local rows come from this browser's queue; everything about a case comes
 * from the server's last answer and is never changed here before the server confirms it.
 */
@Component({
  selector: 'app-offline-reconciliation-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    IbDialogComponent,
    IbButtonDirective,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbPaginationComponent,
    IbTagComponent,
    LocaleInstantPipe,
    LocaleMoneyPipe,
    LucideAlertTriangle,
    LucideCheck,
    LucideChevronLeft,
    LucideChevronRight,
    LucideInbox,
    LucideMonitor,
    LucidePrinter,
    LucideRefreshCw,
    LucideSearch,
    LucideShieldCheck,
    LucideWifiOff,
    LucideX,
    ReconciliationBrowserTabComponent,
    ReconciliationCaseAuditTabComponent,
    ReconciliationCaseInvoiceTabComponent,
    ReconciliationLicenceHistoryComponent,
    ReconciliationRecoveryTabComponent,
    TillPendingActionsComponent,
    TranslocoPipe,
  ],
  templateUrl: './offline-reconciliation-page.component.html',
  styleUrls: ['./offline-reconciliation-page.component.scss', './offline-reconciliation-page.responsive.scss'],
})
export class OfflineReconciliationPageComponent {
  private readonly reconciliation = inject(OfflineReconciliationService);
  private readonly queueSync = inject(OfflineSalesQueueSyncService);
  private readonly queueDb = inject(OfflineSalesQueueIndexedDbService);
  private readonly deviceSettings = inject(OfflineSalesDeviceSettingsStorage);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly auth = inject(AuthService);
  private readonly context = inject(ShopContextService);
  private readonly network = inject(NetworkStatusService);
  private readonly downloads = inject(BlobDownloadService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly transloco = inject(TranslocoService);
  private readonly locale = inject(LOCALE_ID);
  private readonly formatter = inject(LocaleFormattingService);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly shortcuts = inject(IbShortcutRegistryService, { optional: true });
  /** Option labels are read out by screen readers, so they are translated text and follow language changes. */
  private readonly activeLang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  private readonly detailHeading = viewChild<ElementRef<HTMLElement>>('detailHeading');
  readonly narrowCaseLayout = toSignal(
    inject(BreakpointObserver).observe('(max-width: 1024px)').pipe(map(({ matches }) => matches)),
    { initialValue: false },
  );

  readonly pageSize = PAGE_SIZE;
  readonly reasonMaxLength = RESOLVE_REASON_MAX_LENGTH;
  readonly statusFilterOptions = computed(() => {
    this.activeLang();
    return STATUS_FILTER_OPTIONS.map((option) => ({
      value: option.value,
      label: this.transloco.translate(option.label),
    }));
  });
  readonly actionLabelKey = actionLabelKey;
  readonly caseStatusLabelKey = caseStatusLabelKey;
  readonly caseStatusSeverity = caseStatusSeverity;
  readonly issueTypeLabelKey = issueTypeLabelKey;

  readonly canReachApi = this.network.canReachApi;
  readonly isOffline = computed(() => !this.canReachApi());
  readonly canRecover = this.permissions.canRecoverOfflineInvoices;
  /** Owners and managers see every action the server allows; staff may only escalate their own cases. */
  readonly isReviewer = this.permissions.isOwnerOrManagerOfActiveShop;
  private readonly shopId = computed(() => this.auth.session()?.activeShopId ?? null);
  private readonly userId = computed(() => this.auth.session()?.user.id ?? null);
  private readonly deviceId = computed(() => {
    const shopId = this.shopId();
    return shopId ? (this.deviceSettings.loadSettings(shopId)?.deviceId ?? null) : null;
  });

  // Tab navigation.
  readonly activeTab = signal<ReconciliationTab>('cases');
  readonly detailSubTab = signal<CaseDetailTab>('overview');
  readonly caseFilterQuery = signal('');

  // Device queue (this browser's local queue).
  readonly visibleCounts = this.queueSync.visibleCounts;
  readonly reviewRows = this.queueSync.reviewSales;
  readonly awaitingRows = this.queueSync.awaitingIssuerSales;
  /** Live from the sync service, so a background sync run moves a row between groups without a reload. */
  readonly localRecords = this.queueSync.unsentSales;
  readonly localState = signal<LoadState>('loading');
  readonly retryingIds = signal<ReadonlySet<string>>(new Set());
  readonly unsentRows = computed(() => {
    const userId = this.userId();
    return this.localRecords()
      .filter((record) => UNSENT_STATUSES.has(record.status) && isSubmittableBy(record, userId))
      .sort((a, b) => a.soldAt.localeCompare(b.soldAt));
  });
  readonly localWaitingCount = computed(
    () => this.unsentRows().length + this.reviewRows().length + this.awaitingRows().length,
  );
  readonly hasLocalRows = computed(() => this.localWaitingCount() > 0);
  readonly browserTabBadgeTone = computed<IbTagTone>(() => {
    if (this.visibleCounts().failed > 0) return 'danger';
    return this.localWaitingCount() > 0 ? 'warn' : 'success';
  });

  // Server cases.
  readonly statusFilter = signal<ReconciliationStatusFilter>('open');
  readonly page = signal(1);
  readonly casePage = signal<ReconciliationCasePage | null>(null);
  readonly casesState = signal<LoadState>('idle');
  readonly cases = computed(() => [...(this.casePage()?.items ?? [])]);
  readonly filteredCases = computed(() => {
    this.activeLang();
    const query = this.caseFilterQuery().trim().toLowerCase();
    const items = this.cases();
    if (!query) return items;
    return items.filter((item) => {
      const invoice = (item.invoiceNumber ?? '').toLowerCase();
      const reason = this.transloco.translate(this.reasonKey(item.reasonCodes)).toLowerCase();
      const issue = this.transloco.translate(issueTypeLabelKey(item.issueType)).toLowerCase();
      return invoice.includes(query) || reason.includes(query) || issue.includes(query);
    });
  });
  readonly totalCases = computed(() => this.casePage()?.totalCount ?? 0);
  readonly unresolvedCaseCount = computed(() => this.casePage()?.unresolvedCount ?? null);
  readonly skeletonRows = [1, 2, 3, 4];
  private casesRequest = 0;

  // Case detail.
  readonly selectedCaseId = signal<string | null>(null);
  readonly selectedCase = signal<ReconciliationCase | null>(null);
  readonly detailState = signal<LoadState>('idle');
  private detailRequest = 0;
  readonly selectedCaseIndex = computed(() => {
    const selectedId = this.selectedCaseId();
    if (!selectedId) return -1;
    return this.filteredCases().findIndex((item) => item.caseId === selectedId);
  });
  readonly previousCaseId = computed(() => {
    const idx = this.selectedCaseIndex();
    return idx > 0 ? this.filteredCases()[idx - 1].caseId : null;
  });
  readonly nextCaseId = computed(() => {
    const idx = this.selectedCaseIndex();
    const list = this.filteredCases();
    return idx >= 0 && idx < list.length - 1 ? list[idx + 1].caseId : null;
  });
  readonly invoiceLineCount = computed(
    () => this.selectedCase()?.submission?.invoice.lines.length ?? 0,
  );
  readonly auditEventCount = computed(() => this.selectedCase()?.events.length ?? 0);

  // Resolve form.
  readonly resolveLocked = signal(false);
  evidenceStatus: '' | 'Recorded' | 'Unknown' = '';
  evidenceReason = '';
  evidenceMethod: TenderMethod | '' = '';
  readonly evidenceMethods: TenderMethod[] = ['Cash', 'Upi', 'Card', 'BankTransfer', 'Cheque'];
  readonly resolveAction = signal<ReconciliationAction | null>(null);
  readonly resolveReason = signal('');
  readonly resolveLinkedOperationId = signal('');
  readonly resolveAttempted = signal(false);
  readonly resolving = signal(false);
  readonly resolveMessage = signal<ConsoleMessage | null>(null);
  private resolveIntent: PendingSubmission | null = null;
  readonly actionOptions = computed(() => {
    this.activeLang();
    return (this.selectedCase()?.availableActions ?? []).map((value) => ({
      value,
      label: this.transloco.translate(actionLabelKey(value)),
    }));
  });
  readonly needsLinkedOperation = computed(() => {
    const action = this.resolveAction();
    return action !== null && LINKED_OPERATION_ACTIONS.includes(action);
  });
  /** The server's link candidates for the chosen action, as translated option labels. */
  readonly linkOptions = computed(() => {
    this.activeLang();
    const kind = CANDIDATE_KIND[this.resolveAction() ?? 'Escalate'];
    if (!kind) return [];
    return (this.selectedCase()?.linkCandidates ?? [])
      .filter((candidate) => candidate.kind === kind)
      .map((candidate) => ({
        value: candidate.operationId,
        label: this.candidateLabel(candidate),
      }));
  });
  readonly trimmedReasonLength = computed(() => this.resolveReason().trim().length);
  readonly actionErrorKey = computed(() =>
    this.resolveAction() === null
      ? 'sales.offlineReconciliation.resolve.validation.actionRequired'
      : null,
  );
  readonly reasonErrorKey = computed(() => {
    const length = this.trimmedReasonLength();
    if (length === 0) return 'sales.offlineReconciliation.resolve.validation.reasonRequired';
    return length > RESOLVE_REASON_MAX_LENGTH
      ? 'sales.offlineReconciliation.resolve.validation.reasonTooLong'
      : null;
  });
  readonly linkedErrorKey = computed(() => {
    if (!this.needsLinkedOperation()) return null;
    const value = this.resolveLinkedOperationId();
    return this.linkOptions().some((option) => option.value === value)
      ? null
      : 'sales.offlineReconciliation.resolve.validation.linkedRequired';
  });
  readonly canResolve = computed(() => {
    const current = this.selectedCase();
    return (
      this.canReachApi() &&
      !this.resolving() &&
      current !== null &&
      current.status !== 'Resolved' &&
      current.availableActions.length > 0
    );
  });

  // Support bundle.
  readonly lastExport = signal<SupportExportRecord | null>(null);
  /** Files just handed to the browser to save; they count for the hand-off only once the user confirms. */
  readonly pendingExport = signal<SupportExportRecord | null>(null);
  readonly exporting = signal(false);
  readonly exportErrorKey = signal<string | null>(null);
  readonly importFile = signal<{ readonly name: string; readonly text: string } | null>(null);
  readonly importing = signal(false);
  readonly importErrorKey = signal<string | null>(null);
  readonly importResults = signal<RecoverySubmissionResult | null>(null);
  private importIntent: PendingSubmission | null = null;

  readonly handoff = computed(() => assessDeviceHandoff(this.localRecords(), this.lastExport()));

  constructor() {
    let previouslyReachable: boolean | null = null;
    effect(() => {
      const reachable = this.canReachApi();
      untracked(() => {
        if (reachable && previouslyReachable !== true) {
          this.loadCases();
          if (this.selectedCaseId()) this.loadSelectedCase();
        }
        previouslyReachable = reachable;
      });
    });

    this.lastExport.set(this.readLastExport());
    void this.reloadLocalRecords();
    this.registerScreenShortcuts();
  }

  selectTab(tab: ReconciliationTab): void {
    this.activeTab.set(tab);
  }

  selectDetailTab(tab: CaseDetailTab): void {
    this.detailSubTab.set(tab);
  }

  onCaseFilterChange(value: string): void {
    this.caseFilterQuery.set(value);
  }

  openPreviousCase(): void {
    const id = this.previousCaseId();
    if (id) this.openCase(id);
  }

  openNextCase(): void {
    const id = this.nextCaseId();
    if (id) this.openCase(id);
  }

  tagTone(severity: 'success' | 'info' | 'warn' | 'danger' | 'secondary'): IbTagTone {
    return severity === 'secondary' ? 'neutral' : severity;
  }

  private registerScreenShortcuts(): void {
    if (!this.shortcuts) {
      return;
    }
    const group = this.transloco.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'reconciliation-refresh',
          keys: 'R',
          displayKeys: ['R'],
          label: this.transloco.translate('sales.offlineReconciliation.refresh'),
          group,
          enabled: () => !this.isOffline() && this.casesState() !== 'loading',
          run: () => this.refreshCases(),
        },
        {
          id: 'reconciliation-focus-cases',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('sales.offlineReconciliation.cases.title'),
          group,
          run: () => {
            this.activeTab.set('cases');
            afterNextRender(
              () => {
                const firstBtn = this.element.nativeElement.querySelector<HTMLElement>(
                  '.case-search-input, .case-open-btn, .case-status-filter button',
                );
                firstBtn?.focus();
              },
              { injector: this.injector },
            );
          },
        },
      ],
      this.destroyRef,
    );
  }

  // ---- Device queue -------------------------------------------------------------------------------------------

  salePrintHref(saleId: string): string {
    return `/sales/${encodeURIComponent(saleId)}/print`;
  }

  isRetrying(clientSaleId: string): boolean {
    return this.retryingIds().has(clientSaleId);
  }

  async retry(clientSaleId: string): Promise<void> {
    const shopId = this.shopId();
    const deviceId = this.deviceId();
    if (!shopId || !deviceId || !this.canReachApi() || this.isRetrying(clientSaleId)) return;

    this.retryingIds.update((ids) => new Set([...ids, clientSaleId]));
    try {
      await this.queueSync.retryQueuedSale(shopId, deviceId, clientSaleId);
    } finally {
      this.retryingIds.update((ids) => new Set([...ids].filter((id) => id !== clientSaleId)));
      await this.reloadLocalRecords();
    }
  }

  async reloadLocalRecords(): Promise<void> {
    const shopId = this.shopId();
    const deviceId = this.deviceId();
    if (!shopId || !deviceId) {
      this.localState.set('ready');
      return;
    }

    try {
      await this.queueSync.refreshActiveStatusCounts();
      this.localState.set('ready');
    } catch {
      this.localState.set('error');
    }
  }

  // ---- Server cases ---------------------------------------------------------------------------------------------

  onStatusFilterChange(value: ReconciliationStatusFilter | null): void {
    if (!value || this.isOffline()) return;
    this.statusFilter.set(value);
    this.page.set(1);
    this.loadCases();
  }

  onPageChange(nextPage: number): void {
    if (this.isOffline()) return;
    this.page.set(Math.max(1, nextPage));
    this.loadCases();
  }

  refreshCases(): void {
    this.loadCases();
  }

  private loadCases(): void {
    if (!this.canReachApi()) return;

    const request = ++this.casesRequest;
    this.casesState.set('loading');
    this.reconciliation
      .listCases(this.statusFilter(), this.page(), PAGE_SIZE)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          if (request !== this.casesRequest) return;
          this.casePage.set({
            items: result?.items ?? [],
            page: result?.page ?? this.page(),
            pageSize: result?.pageSize ?? PAGE_SIZE,
            totalCount: result?.totalCount ?? 0,
            unresolvedCount: result?.unresolvedCount ?? 0,
          });
          this.casesState.set('ready');
        },
        error: () => {
          if (request !== this.casesRequest) return;
          this.casesState.set('error');
        },
      });
  }

  // ---- Case detail ----------------------------------------------------------------------------------------------

  openCase(caseId: string): void {
    this.activeTab.set('cases');
    if (this.selectedCaseId() !== caseId) {
      this.selectedCase.set(null);
      this.detailSubTab.set('overview');
      this.resetResolveForm();
      this.resolveMessage.set(null);
    }
    this.selectedCaseId.set(caseId);
    this.loadSelectedCase(true);
  }

  closeCase(): void {
    this.detailRequest += 1;
    this.selectedCaseId.set(null);
    this.selectedCase.set(null);
    this.detailState.set('idle');
    this.detailSubTab.set('overview');
    this.resetResolveForm();
    this.resolveMessage.set(null);
  }

  /** A case carries one reason code today; the first one names it. */
  reasonKey(reasonCodes: readonly string[]): string {
    return offlineReviewReasonKey(reasonCodes[0] ?? null);
  }

  personName(person: ReconciliationPerson | null): string | null {
    const name = person?.displayName.trim() ?? '';
    return name.length > 0 ? name : null;
  }

  private loadSelectedCase(focusWhenLoaded = false): void {
    const caseId = this.selectedCaseId();
    if (!caseId) return;
    if (!this.canReachApi()) {
      if (!this.selectedCase()) this.detailState.set('idle');
      return;
    }

    const request = ++this.detailRequest;
    this.detailState.set('loading');
    this.reconciliation
      .getCase(caseId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => {
          if (request !== this.detailRequest) return;
          this.selectedCase.set(detail);
          this.detailState.set('ready');
          const action = this.resolveAction();
          if (action && !detail.availableActions.includes(action)) this.resolveAction.set(null);
          if (
            !this.linkOptions().some((option) => option.value === this.resolveLinkedOperationId())
          ) {
            this.resolveLinkedOperationId.set('');
          }
          if (focusWhenLoaded) this.focusDetail();
        },
        error: () => {
          if (request !== this.detailRequest) return;
          this.detailState.set('error');
        },
      });
  }

  private focusDetail(): void {
    afterNextRender(() => this.detailHeading()?.nativeElement.focus(), { injector: this.injector });
  }

  /** Reloads the open case, for example after recording the adjustment a link needs. */
  reloadCase(): void {
    this.loadSelectedCase();
  }

  formatWhen(value: string): string {
    return this.formatter.formatInstant(value);
  }

  formatQuantity(value: number | null): string {
    return formatNumber(value ?? 0, this.locale, '1.0-3');
  }

  private candidateLabel(candidate: ReconciliationLinkCandidate): string {
    const date = this.formatWhen(candidate.occurredAt);
    return candidate.kind === 'Adjustment'
      ? this.transloco.translate('sales.offlineReconciliation.resolve.candidateAdjustment', {
          number: candidate.label,
          quantity: this.formatQuantity(candidate.quantity),
          date,
        })
      : this.transloco.translate('sales.offlineReconciliation.resolve.candidateSale', {
          invoice: candidate.label,
          date,
        });
  }

  // ---- Resolve --------------------------------------------------------------------------------------------------

  submitResolve(): void {
    if (this.resolveLocked()) return;
    this.resolveAttempted.set(true);
    const current = this.selectedCase();
    const action = this.resolveAction();
    if (
      !current ||
      !action ||
      !this.canResolve() ||
      this.reasonErrorKey() !== null ||
      this.linkedErrorKey() !== null ||
      !current.availableActions.includes(action)
    ) {
      return;
    }

    const reason = this.resolveReason().trim();
    const linkedOperationId = this.needsLinkedOperation() ? this.resolveLinkedOperationId() : null;
    const signature = JSON.stringify([
      current.caseId,
      current.version,
      action,
      reason,
      linkedOperationId,
    ]);
    if (this.resolveIntent?.signature !== signature) {
      this.resolveIntent = { signature, operationId: crypto.randomUUID() };
    }

    let tillReconciliationEvidence: ResolveReconciliationCaseRequest['tillReconciliationEvidence'];
    if (action === 'ReconcileTillSale') {
      const built = this.buildTillEvidence(current);
      if (!built) {
        this.resolveMessage.set({ kind: 'error', key: 'tills.evidenceRequired' });
        return;
      }
      tillReconciliationEvidence = built;
    }

    const request: ResolveReconciliationCaseRequest = {
      operationId: this.resolveIntent.operationId,
      // eslint-disable-next-line @typescript-eslint/no-non-null-assertion -- The reconciliation scope supplies both owner identifiers.
      tillOwner: { userId: this.userId()!, shopId: this.shopId()! },
      ...(action === 'ReconcileTillSale' ? { tillReconciliationEvidence } : {}),
      expectedVersion: current.version,
      action,
      reason,
      linkedOperationId,
    };

    const submittedCaseId = current.caseId;
    this.resolving.set(true);
    this.resolveMessage.set(null);
    this.reconciliation
      .resolveCase(current.caseId, request)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          this.resolving.set(false);
          this.loadCases();
          if (this.selectedCaseId() !== submittedCaseId) return;
          this.resolveIntent = null;
          this.selectedCase.set(updated);
          this.resetResolveForm();
          this.resolveMessage.set({
            kind: 'success',
            key: 'sales.offlineReconciliation.resolve.success',
          });
        },
        error: (error: unknown) => this.handleResolveError(error, submittedCaseId),
      });
  }

  // eslint-disable-next-line complexity -- Evidence must match the frozen invoice before resubmission.
  private buildTillEvidence(
    current: ReconciliationCase,
  ): ResolveReconciliationCaseRequest['tillReconciliationEvidence'] | null {
    const invoice = current.submission?.invoice;
    const hasFrozen = !!(
      invoice &&
      (invoice.till != null ||
        invoice.tenderLines != null ||
        invoice.tillBusinessDate != null ||
        invoice.tillCashierId != null)
    );
    if (
      !invoice ||
      !this.evidenceStatus ||
      !this.evidenceReason.trim() ||
      (this.evidenceStatus === 'Unknown' && hasFrozen) ||
      (this.evidenceStatus === 'Recorded' &&
        invoice.paidAmount > 0 &&
        invoice.tenderLines == null &&
        !this.evidenceMethod)
    ) {
      return null;
    }
    return {
      evidenceStatus: this.evidenceStatus,
      reason: this.evidenceReason.trim(),
      tenderLines:
        this.evidenceStatus === 'Unknown'
          ? []
          : structuredClone(
              invoice.tenderLines ??
                (invoice.paidAmount > 0
                  ? [{ method: this.evidenceMethod as TenderMethod, appliedAmount: invoice.paidAmount }]
                  : []),
            ),
    };
  }

  private handleResolveError(error: unknown, submittedCaseId: string): void {
    this.resolving.set(false);
    const stillOpen = this.selectedCaseId() === submittedCaseId;
    if (isUncertainFailure(error)) {
      if (!stillOpen) return;
      this.resolveMessage.set({ kind: 'error', key: this.uncertainFailureKey(error) });
      return;
    }

    if (stillOpen) this.resolveIntent = null;
    const status = (error as { status?: number }).status;
    const code = serverErrorCode(error);
    if (status === 409) {
      this.loadCases();
      if (!stillOpen) return;
      const key = reconciliationErrorKey(code);
      this.resolveMessage.set({
        kind: 'error',
        key: key === GENERIC_ERROR_KEY ? CASE_CHANGED_KEY : key,
      });
      this.loadSelectedCase();
      return;
    }

    if (stillOpen) {
      this.resolveMessage.set({ kind: 'error', key: reconciliationErrorKey(code) });
    }
  }

  private resetResolveForm(): void {
    this.resolveAction.set(null);
    this.resolveReason.set('');
    this.resolveLinkedOperationId.set('');
    this.resolveAttempted.set(false);
    this.resolveIntent = null;
  }

  // ---- Support bundle -------------------------------------------------------------------------------------------

  async exportBundle(): Promise<void> {
    const scope = this.context.scope();
    const deviceId = this.deviceId();
    if (!scope?.shopId || !deviceId || this.exporting() || !this.canHandOffBundle(scope)) return;

    const { shopId } = scope;
    this.exporting.set(true);
    this.exportErrorKey.set(null);
    this.pendingExport.set(null);
    try {
      const records = await this.queueDb.getAllByShopDevice(shopId, deviceId);
      const exportedAt = new Date().toISOString();
      const parts = await buildSupportBundle(records, { shopId, deviceId, exportedAt });
      if (!this.canHandOffBundle(scope)) return;
      if (parts.length === 0) {
        this.exportErrorKey.set('sales.offlineReconciliation.bundle.exportEmpty');
        return;
      }

      for (const part of parts) {
        this.downloads.download(new Blob([part.text], { type: 'application/json' }), part.fileName);
        if (!this.canHandOffBundle(scope)) return;
      }
      this.pendingExport.set({
        exportedAt,
        files: parts.map((part) => ({ fileName: part.fileName, checksum: part.checksum })),
        clientSaleIds: parts.flatMap((part) => part.clientSaleIds),
      });
    } catch {
      if (this.canHandOffBundle(scope)) {
        this.exportErrorKey.set('sales.offlineReconciliation.bundle.exportError');
      }
    } finally {
      this.exporting.set(false);
    }
  }

  private canHandOffBundle(scope: ShopScope): boolean {
    return (
      !this.destroyRef.destroyed &&
      !this.context.dataRestricted() &&
      this.context.epoch() === scope.epoch &&
      this.shopId() === scope.shopId &&
      this.userId() === scope.userId
    );
  }

  /** The user saw every file saved: from now on the hand-off counts these invoices as carried by the export. */
  async confirmExportSaved(): Promise<void> {
    const exported = this.pendingExport();
    if (!exported) return;

    this.writeLastExport(exported);
    this.lastExport.set(exported);
    this.pendingExport.set(null);
    await this.queueSync.refreshActiveStatusCounts().catch(() => undefined);
  }

  discardPendingExport(): void {
    this.pendingExport.set(null);
  }

  async onImportFileSelected(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement | null;
    const file = input?.files?.[0] ?? null;
    if (!file) return;

    this.importResults.set(null);
    this.importErrorKey.set(null);
    try {
      if (file.size > MAX_BUNDLE_BYTES) {
        this.importFile.set(null);
        this.importErrorKey.set(BUNDLE_TOO_LARGE_KEY);
        return;
      }
      this.importFile.set({ name: file.name, text: await readFileText(file) });
    } catch {
      this.importFile.set(null);
      this.importErrorKey.set('sales.offlineReconciliation.bundle.readError');
    } finally {
      if (input) input.value = '';
    }
  }

  submitImport(): void {
    const file = this.importFile();
    if (!file || !this.canRecover() || !this.canReachApi() || this.importing()) return;

    if (this.importIntent?.signature !== file.text) {
      this.importIntent = { signature: file.text, operationId: crypto.randomUUID() };
    }
    const operationId = this.importIntent.operationId;

    this.importing.set(true);
    this.importErrorKey.set(null);
    this.reconciliation
      .submitRecoveryBundle(file.text, operationId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.importIntent = null;
          this.importing.set(false);
          this.importFile.set(null);
          this.importResults.set(result);
          this.loadCases();
        },
        error: (error: unknown) => {
          this.importing.set(false);
          if (isUncertainFailure(error)) {
            this.importErrorKey.set(this.uncertainFailureKey(error));
            return;
          }

          this.importIntent = null;
          const status = (error as { status?: number }).status;
          this.importErrorKey.set(
            status === 413 ? BUNDLE_TOO_LARGE_KEY : reconciliationErrorKey(serverErrorCode(error)),
          );
        },
      });
  }

  private uncertainFailureKey(error: unknown): string {
    return (error as { status?: number }).status === 0 ? NETWORK_ERROR_KEY : GENERIC_ERROR_KEY;
  }

  private lastExportStorageKey(): string | null {
    const shopId = this.shopId();
    const deviceId = this.deviceId();
    return shopId && deviceId ? `${LAST_EXPORT_KEY_PREFIX}:${shopId}:${deviceId}` : null;
  }

  private readLastExport(): SupportExportRecord | null {
    const key = this.lastExportStorageKey();
    if (!key) return null;
    try {
      const parsed = JSON.parse(localStorage.getItem(key) ?? 'null') as
        | (Partial<SupportExportRecord> & {
            readonly fileName?: unknown;
            readonly checksum?: unknown;
          })
        | null;
      if (
        !parsed ||
        typeof parsed.exportedAt !== 'string' ||
        !Array.isArray(parsed.clientSaleIds) ||
        !parsed.clientSaleIds.every((id) => typeof id === 'string')
      ) {
        return null;
      }

      const files =
        typeof parsed.fileName === 'string' && typeof parsed.checksum === 'string'
          ? [{ fileName: parsed.fileName, checksum: parsed.checksum }]
          : parsed.files;
      if (
        !Array.isArray(files) ||
        files.length === 0 ||
        !files.every(
          (file) => typeof file?.fileName === 'string' && typeof file?.checksum === 'string',
        )
      ) {
        return null;
      }

      return { exportedAt: parsed.exportedAt, files, clientSaleIds: parsed.clientSaleIds };
    } catch {
      return null;
    }
  }

  private writeLastExport(record: SupportExportRecord): void {
    const key = this.lastExportStorageKey();
    if (!key) return;
    try {
      localStorage.setItem(key, JSON.stringify(record));
    } catch {
      // Storage full or blocked: the hand-off notice still counts this export until the page is reloaded.
    }
  }
}

async function readFileText(file: File): Promise<string> {
  if (typeof file.text === 'function') return await file.text();
  return await new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result ?? ''));
    reader.onerror = () => reject(reader.error);
    reader.readAsText(file);
  });
}
