import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { DestroyRef } from '@angular/core';
import {
  DEFAULT_DIRECTORY_QUERY,
  EMPTY_SUPPLIER_SUMMARY,
  PartyStatus,
} from '../../../shared/models/party-directory.models';
import { CommonModule } from '@angular/common';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { ButtonModule } from 'primeng/button';
import { SkeletonModule } from 'primeng/skeleton';

import { AuthService } from '../../../core/auth/auth.service';
import { AddSupplierOverlayComponent } from '../components/add-supplier-overlay.component';
import { EditSupplierOverlayComponent } from '../components/edit-supplier-overlay.component';
import { MakePaymentOverlayComponent } from '../components/make-payment-overlay.component';
import { SupplierDetailComponent } from '../components/supplier-detail.component';
import { Supplier } from '../services/supplier.service';
import { SuppliersFacade } from '../state/suppliers.facade';
import { SuppliersTableComponent } from '../components/suppliers-table.component';

@Component({
  selector: 'app-suppliers-page',
  standalone: true,
  imports: [
    CommonModule,
    ButtonModule,
    SkeletonModule,
    DefinitionAccessNoticeComponent,
    AddSupplierOverlayComponent,
    EditSupplierOverlayComponent,
    MakePaymentOverlayComponent,
    SupplierDetailComponent,
    SuppliersTableComponent,
    TranslocoPipe,
  ],
  templateUrl: './suppliers-page.component.html',
  styleUrl: './suppliers-page.component.scss',
})
export class SuppliersPageComponent {
  private readonly authService = inject(AuthService);
  private readonly suppliersFacade = inject(SuppliersFacade);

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
  private directorySearchTimer: ReturnType<typeof setTimeout> | undefined;
  private readonly directoryDestroy = inject(DestroyRef).onDestroy(() =>
    clearTimeout(this.directorySearchTimer),
  );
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
  private loadDirectoryPage(pageNumber: number, pageSize = this.pageSize()): void {
    this.suppliersFacade.loadDirectory({
      search: this.searchValue().trim(),
      status: this.statusFilter(),
      pageNumber,
      pageSize,
      includeSystem: false,
    });
  }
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
  readonly canAddSupplier = computed(() => this.canManageSuppliers() && !this.definitionAccess.blockingMessage());
  readonly canMakePayment = computed(() =>
    ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );

  constructor() {
    this.loadDirectoryPage(1);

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

  onOpenAddSupplier(): void {
    if (!this.canAddSupplier()) return;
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
}
