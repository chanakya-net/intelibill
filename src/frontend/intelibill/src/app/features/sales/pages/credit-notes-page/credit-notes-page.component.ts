import { BreakpointObserver } from '@angular/cdk/layout';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import {
  IbButtonDirective,
  IbDialogComponent,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideAlertCircle,
  LucideCheck,
  LucideChevronDown,
  LucideChevronLeft,
  LucideChevronRight,
  LucideFileText,
  LucideRefreshCw,
  LucideSearch,
  LucideUndo2,
} from '@lucide/angular';
import { BrnCollapsible, BrnCollapsibleContent } from '@spartan-ng/brain/collapsible';
import { firstValueFrom, map } from 'rxjs';

import { AuthService } from '../../../../core/auth/auth.service';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import type {
  CreditNoteDetailDto,
  CreditNoteListItemDto,
  CreditNoteListStatusFilter,
  CreditNoteStatus,
  CreditNotesQueryParams,
  VoidCreditNoteRequest,
} from '../../services/sale.models';
import { SaleService } from '../../services/sale.service';
import { CreditNoteDetailPanelComponent } from './credit-note-detail-panel.component';
import {
  CREDIT_NOTE_PAGE_SIZE_OPTIONS,
  CREDIT_NOTE_STATUS_OPTIONS,
  creditNoteStatusKey,
  creditNoteStatusTone,
  formatCreditNoteCurrency,
  formatCreditNoteDateTime,
} from './credit-notes.util';

@Component({
  selector: 'app-credit-notes-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    BrnCollapsible,
    BrnCollapsibleContent,
    CreditNoteDetailPanelComponent,
    FormsModule,
    IbButtonDirective,
    IbDialogComponent,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideAlertCircle,
    LucideCheck,
    LucideChevronDown,
    LucideChevronLeft,
    LucideChevronRight,
    LucideFileText,
    LucideRefreshCw,
    LucideSearch,
    LucideUndo2,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  templateUrl: './credit-notes-page.component.html',
  styleUrl: './credit-notes-page.component.scss',
})
export class CreditNotesPageComponent implements OnInit, OnDestroy {
  private readonly authService = inject(AuthService);
  private readonly saleService = inject(SaleService);
  private readonly breakpointObserver = inject(BreakpointObserver);
  private readonly destroyRef = inject(DestroyRef);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly shortcuts = inject(IbShortcutRegistryService, { optional: true });
  private readonly transloco = inject(TranslocoService, { optional: true });
  private searchTimer: ReturnType<typeof setTimeout> | null = null;
  private detailRequestId = 0;

  readonly notes = signal<CreditNoteListItemDto[]>([]);
  readonly totalCount = signal(0);
  readonly pageNumber = signal(1);
  readonly pageSize = signal(20);
  readonly searchValue = signal('');
  readonly debouncedSearchValue = signal('');
  readonly statusFilter = signal<CreditNoteListStatusFilter>('all');
  readonly verifyCode = signal('');
  readonly expandedNoteCode = signal<string | null>(null);
  readonly selectedCreditNote = signal<CreditNoteDetailDto | null>(null);
  readonly loadingNotes = signal(false);
  readonly loadingDetail = signal(false);
  readonly listErrorMessage = signal('');
  readonly detailErrorMessage = signal('');
  readonly voidDialogVisible = signal(false);
  readonly voidTargetCreditNote = signal<CreditNoteDetailDto | null>(null);
  readonly voidReason = signal('');
  readonly voidLoading = signal(false);
  readonly voidErrorMessage = signal('');

  readonly isMobileViewport = toSignal(
    this.breakpointObserver.observe('(max-width: 720px)').pipe(map((state) => state.matches)),
    { initialValue: false },
  );

  readonly isSelectedInVisibleList = computed(() => {
    const code = this.expandedNoteCode();
    return !!code && this.notes().some((item) => item.code === code);
  });

  readonly showStandaloneDetail = computed(
    () =>
      !this.isSelectedInVisibleList() &&
      (!!this.selectedCreditNote() || (this.loadingDetail() && !!this.expandedNoteCode())),
  );

  readonly activeShopRole = computed(() => {
    const session = this.authService.session();
    if (!session) return '';
    const activeShop =
      session.shops.find((shop) => shop.shopId === session.activeShopId) ??
      session.shops.find((shop) => shop.isDefault);
    return activeShop?.role ?? '';
  });

  readonly canManageCreditNotes = computed(() =>
    ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );

  readonly statusOptions = CREDIT_NOTE_STATUS_OPTIONS;
  readonly pageSizeOptions = CREDIT_NOTE_PAGE_SIZE_OPTIONS;
  readonly getStatusTone = creditNoteStatusTone;
  readonly getStatusTranslationKey = creditNoteStatusKey;
  readonly formatCurrency = formatCreditNoteCurrency;
  readonly formatDateTime = formatCreditNoteDateTime;

  ngOnInit(): void {
    this.registerScreenShortcuts();
    void this.loadNotes();
  }

  ngOnDestroy(): void {
    this.clearSearchTimer();
  }

  isNoteExpanded(code: string): boolean {
    return this.expandedNoteCode() === code;
  }

  onSearchChange(value: string): void {
    this.searchValue.set(value);
    this.pageNumber.set(1);
    this.scheduleSearchRefresh();
  }

  onStatusChange(value: CreditNoteListStatusFilter): void {
    this.statusFilter.set(value);
    this.pageNumber.set(1);
    this.clearSearchTimer();
    this.debouncedSearchValue.set(this.searchValue().trim());
    void this.loadNotes();
  }

  onPageChange(nextPage: number): void {
    const clamped = Math.min(Math.max(1, nextPage), this.totalPages());
    if (clamped === this.pageNumber()) {
      return;
    }
    this.pageNumber.set(clamped);
    void this.loadNotes();
  }

  onPageSizeChange(nextPageSize: number): void {
    this.pageSize.set(nextPageSize);
    this.pageNumber.set(1);
    this.clearSearchTimer();
    this.debouncedSearchValue.set(this.searchValue().trim());
    void this.loadNotes();
  }

  refreshNotes(): void {
    void this.loadNotes();
  }

  clearFilters(): void {
    this.clearSearchTimer();
    this.searchValue.set('');
    this.debouncedSearchValue.set('');
    this.statusFilter.set('all');
    this.pageNumber.set(1);
    this.pageSize.set(20);
    void this.loadNotes();
  }

  closeDetail(): void {
    ++this.detailRequestId;
    this.expandedNoteCode.set(null);
    this.selectedCreditNote.set(null);
    this.loadingDetail.set(false);
    this.detailErrorMessage.set('');
  }

  async onVerifyCode(): Promise<void> {
    const code = this.verifyCode().trim();
    if (!code) {
      return;
    }
    this.expandedNoteCode.set(code);
    await this.loadCreditNoteDetail(code);
  }

  async openCreditNoteFromList(note: CreditNoteListItemDto): Promise<void> {
    if (this.expandedNoteCode() === note.code) {
      this.closeDetail();
      return;
    }
    this.expandedNoteCode.set(note.code);
    await this.loadCreditNoteDetail(note.code);
  }

  canVoidCreditNote(note: CreditNoteDetailDto | null): boolean {
    return !!note && this.canManageCreditNotes() && note.status === 'Active' && !note.isVoided;
  }

  openVoidDialog(): void {
    const note = this.selectedCreditNote();
    if (!this.canVoidCreditNote(note)) {
      return;
    }
    this.voidTargetCreditNote.set(note);
    this.voidReason.set('');
    this.voidErrorMessage.set('');
    this.voidDialogVisible.set(true);
  }

  closeVoidDialog(): void {
    this.voidDialogVisible.set(false);
    this.voidTargetCreditNote.set(null);
    this.voidReason.set('');
    this.voidErrorMessage.set('');
    this.voidLoading.set(false);
  }

  updateVoidReason(reason: string): void {
    this.voidReason.set(reason);
    if (this.voidErrorMessage()) {
      this.voidErrorMessage.set('');
    }
  }

  async submitVoidCreditNote(): Promise<void> {
    const note = this.voidTargetCreditNote();
    if (!note || !this.canVoidCreditNote(note) || this.voidLoading()) {
      return;
    }

    const reason = this.voidReason().trim();
    if (!reason) {
      this.voidErrorMessage.set('sales.creditNotes.void.errors.reasonRequired');
      return;
    }

    this.voidLoading.set(true);
    this.voidErrorMessage.set('');

    try {
      const payload: VoidCreditNoteRequest = { reason };
      await firstValueFrom(this.saleService.voidCreditNote(note.code, payload));
      this.selectedCreditNote.set({ ...note, status: 'Voided', isVoided: true, voidReason: reason });
      this.closeVoidDialog();
      void this.loadNotes();
    } catch {
      this.voidErrorMessage.set('sales.creditNotes.void.errors.submitFailed');
    } finally {
      this.voidLoading.set(false);
    }
  }

  totalPages(): number {
    return Math.max(1, Math.ceil(this.totalCount() / Math.max(1, this.pageSize())));
  }

  private t(key: string): string {
    return this.transloco?.translate(key) ?? key;
  }

  private registerScreenShortcuts(): void {
    if (!this.shortcuts) return;
    const group = this.t('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'credit-notes-focus-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.t('sales.creditNotes.controls.search'),
          group,
          run: () => {
            const input = this.element.nativeElement.querySelector<HTMLInputElement>('.credit-note-search-input');
            input?.focus();
            input?.select();
          },
        },
        {
          id: 'credit-notes-refresh',
          keys: 'R',
          displayKeys: ['R'],
          label: this.t('sales.offlineReconciliation.refresh'),
          group,
          run: () => this.refreshNotes(),
        },
      ],
      this.destroyRef,
    );
  }

  private async loadNotes(): Promise<void> {
    const params: CreditNotesQueryParams = {
      search: this.debouncedSearchValue().trim() || undefined,
      status: this.statusFilter() === 'all' ? undefined : (this.statusFilter() as CreditNoteStatus),
      page: this.pageNumber(),
      pageSize: this.pageSize(),
    };
    this.loadingNotes.set(true);
    this.listErrorMessage.set('');
    try {
      const response = await firstValueFrom(this.saleService.getCreditNotes(params));
      this.notes.set([...response.items]);
      this.totalCount.set(response.totalCount);
      this.pageNumber.set(response.pageNumber);
      this.pageSize.set(response.pageSize);
    } catch {
      this.listErrorMessage.set('sales.creditNotes.errors.loadFailed');
    } finally {
      this.loadingNotes.set(false);
    }
  }

  private async loadCreditNoteDetail(code: string): Promise<void> {
    const requestId = ++this.detailRequestId;
    this.loadingDetail.set(true);
    this.detailErrorMessage.set('');
    this.selectedCreditNote.set(null);
    try {
      const detail = await firstValueFrom(this.saleService.verifyCreditNote(code));
      if (requestId !== this.detailRequestId) return;
      this.expandedNoteCode.set(detail.code);
      this.selectedCreditNote.set(detail);
    } catch {
      if (requestId !== this.detailRequestId) return;
      this.expandedNoteCode.set(null);
      this.selectedCreditNote.set(null);
      this.detailErrorMessage.set('sales.creditNotes.errors.verifyFailed');
    } finally {
      if (requestId === this.detailRequestId) this.loadingDetail.set(false);
    }
  }

  private scheduleSearchRefresh(): void {
    this.clearSearchTimer();
    this.searchTimer = setTimeout(() => {
      this.debouncedSearchValue.set(this.searchValue().trim());
      void this.loadNotes();
    }, 300);
  }

  private clearSearchTimer(): void {
    if (this.searchTimer) {
      clearTimeout(this.searchTimer);
      this.searchTimer = null;
    }
  }
}
