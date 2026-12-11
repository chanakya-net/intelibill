import { CommonModule, DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  IbButtonDirective,
  IbErrorBannerComponent,
  IbKbdComponent,
  IbKpiStripComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  type IbKpiItem,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucidePlus, LucideRefreshCw } from '@lucide/angular';
import { startWith } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import {
  type PartyStatus,
  DEFAULT_DIRECTORY_QUERY,
  EMPTY_SUPPLIER_SUMMARY,
} from '../../../shared/models/party-directory.models';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { AddSupplierOverlayComponent } from '../components/add-supplier-overlay.component';
import { EditSupplierOverlayComponent } from '../components/edit-supplier-overlay.component';
import { MakePaymentOverlayComponent } from '../components/make-payment-overlay.component';
import { SupplierDetailComponent } from '../components/supplier-detail.component';
import { SuppliersTableComponent } from '../components/suppliers-table.component';
import type { Supplier } from '../services/supplier.service';
import { SuppliersFacade } from '../state/suppliers.facade';

@Component({
  selector: 'app-suppliers-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    TranslocoPipe,
    IbButtonDirective,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbKpiStripComponent,
    IbPageHeaderComponent,
    LucidePlus,
    LucideRefreshCw,
    DefinitionAccessNoticeComponent,
    AddSupplierOverlayComponent,
    EditSupplierOverlayComponent,
    MakePaymentOverlayComponent,
    SupplierDetailComponent,
    SuppliersTableComponent,
  ],
  templateUrl: './suppliers-page.component.html',
  styleUrl: './suppliers-page.component.scss',
})
export class SuppliersPageComponent {
  private readonly authService = inject(AuthService);
  private readonly suppliersFacade = inject(SuppliersFacade);
  private readonly transloco = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly document = inject(DOCUMENT);
  private readonly activeLang = toSignal(
    this.transloco.langChanges$.pipe(startWith(this.transloco.getActiveLang())),
    { initialValue: this.transloco.getActiveLang() },
  );

  readonly suppliers = this.suppliersFacade.suppliers;
  readonly userSuppliers = computed(() => this.suppliers());
  readonly directorySummary = computed(
    () => this.suppliersFacade.summary?.() ?? EMPTY_SUPPLIER_SUMMARY,
  );
  readonly totalSuppliers = computed(() => this.directorySummary().totalSuppliers);
  readonly activeSuppliers = computed(() => this.directorySummary().activeSuppliers);
  readonly preferredSuppliers = computed(() => this.directorySummary().preferredSuppliers);
  readonly pendingPayables = computed(() => this.directorySummary().pendingPayables);
  readonly directoryQuery = computed(
    () => this.suppliersFacade.query?.() ?? DEFAULT_DIRECTORY_QUERY,
  );
  readonly pageNumber = computed(() => this.directoryQuery().pageNumber ?? 1);
  readonly pageSize = computed(() => this.directoryQuery().pageSize ?? 20);
  readonly totalCount = computed(() => this.suppliersFacade.totalCount?.() ?? 0);
  readonly searchValue = signal('');
  readonly statusFilter = signal<PartyStatus>('all');
  readonly isLoading = this.suppliersFacade.isLoading;
  readonly serverError = this.suppliersFacade.errorMessage;
  readonly lastMutationType = this.suppliersFacade.lastMutationType;
  readonly lastMutationSucceeded = this.suppliersFacade.lastMutationSucceeded;

  readonly showAddSupplierOverlay = signal(false);
  readonly showEditSupplierOverlay = signal(false);
  readonly showMakePaymentOverlay = signal(false);
  readonly showDetailModal = signal(false);
  readonly editingSupplier = signal<Supplier | null>(null);
  readonly paymentSupplier = signal<Supplier | null>(null);
  readonly detailSupplier = signal<Supplier | null>(null);
  readonly detailSupplierId = signal<string | null>(null);

  readonly session = this.authService.session;
  readonly activeShopRole = computed(() => {
    const session = this.session();
    if (!session) {
      return '';
    }
    const activeShop =
      session.shops.find((shop) => shop.shopId === session.activeShopId) ??
      session.shops.find((shop) => shop.isDefault);
    return activeShop?.role ?? '';
  });
  readonly canManageSuppliers = computed(() => this.activeShopRole().toLowerCase() === 'owner');
  readonly definitionAccess = inject(OperatingAccessHintService);
  readonly canAddSupplier = computed(
    () => this.canManageSuppliers() && !this.definitionAccess.blockingMessage(),
  );
  readonly canMakePayment = computed(() =>
    ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );

  readonly kpiItems = computed<readonly IbKpiItem[]>(() => {
    this.activeLang();
    const total = this.totalSuppliers();
    const payables = this.pendingPayables();
    const active = this.activeSuppliers();
    const preferred = this.preferredSuppliers();
    return [
      {
        id: 'total',
        label: this.transloco.translate('suppliers.summary.total'),
        value: new Intl.NumberFormat('en-IN').format(total),
        meta: this.transloco.translate('suppliers.summary.preferredCount', { count: preferred }),
        tone: 'neutral',
      },
      {
        id: 'payables',
        label: this.transloco.translate('suppliers.summary.pendingPayables'),
        value: new Intl.NumberFormat('en-IN', {
          style: 'currency',
          currency: 'INR',
          maximumFractionDigits: 2,
        }).format(payables),
        meta: this.transloco.translate('suppliers.summary.outstandingBalance'),
        tone: payables > 0 ? 'warn' : 'success',
      },
      {
        id: 'active',
        label: this.transloco.translate('suppliers.summary.active'),
        value: new Intl.NumberFormat('en-IN').format(active),
        meta: this.transloco.translate('suppliers.summary.activeHint'),
        tone: 'success',
      },
      {
        id: 'preferred',
        label: this.transloco.translate('suppliers.preferred'),
        value: new Intl.NumberFormat('en-IN').format(preferred),
        meta: this.transloco.translate('suppliers.summary.preferredHint'),
        tone: 'primary',
      },
    ];
  });

  private directorySearchTimer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    this.destroyRef.onDestroy(() => clearTimeout(this.directorySearchTimer));
    this.loadDirectoryPage(1);
    this.registerScreenShortcuts();

    effect(() => {
      if (!this.lastMutationSucceeded()) {
        return;
      }
      const mutationType = this.lastMutationType();
      if (mutationType === 'add-supplier' && this.showAddSupplierOverlay()) {
        this.showAddSupplierOverlay.set(false);
        this.suppliersFacade.clearMutationStatus();
        return;
      }
      if (mutationType === 'edit-supplier' && this.showEditSupplierOverlay()) {
        this.showEditSupplierOverlay.set(false);
        this.editingSupplier.set(null);
        this.suppliersFacade.clearMutationStatus();
        return;
      }
      if (mutationType === 'make-payment' && this.showMakePaymentOverlay()) {
        this.showMakePaymentOverlay.set(false);
        this.paymentSupplier.set(null);
        this.suppliersFacade.clearMutationStatus();
      }
    });
  }

  onSearchChange(value: string): void {
    this.searchValue.set(value);
    clearTimeout(this.directorySearchTimer);
    this.directorySearchTimer = setTimeout(() => this.loadDirectoryPage(1), 250);
  }

  onStatusChange(value: PartyStatus): void {
    this.statusFilter.set(value);
    clearTimeout(this.directorySearchTimer);
    this.loadDirectoryPage(1);
  }

  onDirectoryPage(event: { page: number; rows: number }): void {
    clearTimeout(this.directorySearchTimer);
    this.loadDirectoryPage(event.page, event.rows);
  }

  onRefresh(): void {
    clearTimeout(this.directorySearchTimer);
    this.loadDirectoryPage(this.pageNumber());
  }

  onOpenAddSupplier(): void {
    if (!this.canAddSupplier()) {
      return;
    }
    this.suppliersFacade.clearError();
    this.suppliersFacade.clearMutationStatus();
    this.showAddSupplierOverlay.set(true);
  }

  onCloseAddSupplier(): void {
    this.showAddSupplierOverlay.set(false);
  }

  onOpenEditSupplier(supplier: Supplier): void {
    if (!this.canManageSuppliers()) {
      return;
    }
    this.suppliersFacade.clearError();
    this.suppliersFacade.clearMutationStatus();
    this.editingSupplier.set(supplier);
    this.showEditSupplierOverlay.set(true);
  }

  onCloseEditSupplier(): void {
    this.showEditSupplierOverlay.set(false);
    this.editingSupplier.set(null);
  }

  onOpenMakePayment(supplier: Supplier): void {
    this.suppliersFacade.clearError();
    this.suppliersFacade.clearMutationStatus();
    this.paymentSupplier.set(supplier);
    this.showMakePaymentOverlay.set(true);
  }

  onCloseMakePayment(): void {
    this.showMakePaymentOverlay.set(false);
    this.paymentSupplier.set(null);
  }

  onOpenSupplierDetail(supplier: Supplier): void {
    this.detailSupplier.set(supplier);
    this.detailSupplierId.set(supplier.supplierId);
    this.showDetailModal.set(true);
  }

  onCloseSupplierDetail(): void {
    this.showDetailModal.set(false);
    this.detailSupplierId.set(null);
    this.detailSupplier.set(null);
  }

  private hasOpenOverlay(): boolean {
    return (
      this.showAddSupplierOverlay() ||
      this.showEditSupplierOverlay() ||
      this.showMakePaymentOverlay() ||
      this.showDetailModal()
    );
  }

  private registerScreenShortcuts(): void {
    const group = this.transloco.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'suppliers-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('common.search'),
          group,
          enabled: () => !this.hasOpenOverlay(),
          run: () => {
            const input = this.document.getElementById('suppliers-search-input');
            if (input instanceof HTMLInputElement) {
              input.focus();
            }
          },
        },
        {
          id: 'suppliers-add',
          keys: 'n',
          displayKeys: ['N'],
          label: this.transloco.translate('suppliers.addSupplier'),
          group,
          enabled: () => !this.hasOpenOverlay() && this.canAddSupplier(),
          run: () => this.onOpenAddSupplier(),
        },
        {
          id: 'suppliers-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('tills.refresh'),
          group,
          enabled: () => !this.hasOpenOverlay(),
          run: () => this.onRefresh(),
        },
      ],
      this.destroyRef,
    );
  }

  private loadDirectoryPage(pageNumber: number, pageSize = this.pageSize()): void {
    this.suppliersFacade.loadDirectory({
      search: this.searchValue().trim(),
      status: this.statusFilter(),
      pageNumber,
      pageSize,
      includeSystem: false,
    });
  }
}
