import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type Subscription, switchMap, timer } from 'rxjs';

import { ShopContextService } from '../../../../core/context/shop-context.service';
import type { ShopScope } from '../../../../core/context/shop-scope';
import { OperatingAccessHintService, OPERATING_ACCESS_ERROR_KEYS } from '../../../billing/status/operating-access-hint.service';
import type { InventoryBatchPage, InventoryBatchPageQuery } from '../../services/inventory-batch-directory.models';
import type { BatchFilters, InventoryBatchDto } from '../../services/inventory.models';
import { InventoryService } from '../../services/inventory.service';

const DEFAULT_FILTERS: BatchFilters = { search: '', status: 'all', fromDate: '', toDate: '' };
const DEFAULT_PAGE_SIZE = 10;
const SEARCH_DELAY_MS = 250;

@Injectable()
export class BatchesDirectoryState {
  private readonly inventory = inject(InventoryService);
  private readonly shopContext = inject(ShopContextService);
  private readonly access = inject(OperatingAccessHintService);
  private readonly destroy = inject(DestroyRef);

  private request?: Subscription;
  private requestScope: ShopScope | null = null;
  private readonly result = signal<InventoryBatchPage | null>(null);
  private readonly resultScope = signal<ShopScope | null>(null);
  private readonly selections = signal<readonly InventoryBatchDto[]>([]);
  private readonly requestedPage = signal(1);
  private readonly requestedSize = signal(DEFAULT_PAGE_SIZE);
  private readonly activeFilters = signal(DEFAULT_FILTERS);
  private readonly pending = signal(false);
  private readonly failed = signal(false);

  readonly authorizedScope = computed(() => {
    const scope = this.resultScope();
    const suspended = this.access.blockingMessage() === OPERATING_ACCESS_ERROR_KEYS['Licence.SecuritySuspended'];
    return suspended || scope !== this.shopContext.scope() ? null : scope;
  });
  readonly batches = computed(() => this.authorizedScope() ? this.result()?.items ?? [] : []);
  readonly pageNumber = this.requestedPage.asReadonly();
  readonly totalCount = computed(() => this.authorizedScope() ? this.result()?.totalCount ?? 0 : 0);
  readonly pageSize = this.requestedSize.asReadonly();
  readonly filters = this.activeFilters.asReadonly();
  readonly loading = this.pending.asReadonly();
  readonly loadError = this.failed.asReadonly();
  readonly selectedRows = computed(() => this.authorizedScope() ? this.selections() : []);
  readonly selectedIds = computed(() => this.selectedRows().map(row => row.id));

  updateFilters(filters: BatchFilters): void {
    const previous = this.activeFilters();
    this.activeFilters.set(filters);
    const sameFacets = filters.status === previous.status
      && filters.fromDate === previous.fromDate
      && filters.toDate === previous.toDate;
    if (sameFacets && filters.search.trim() === previous.search.trim()) return;

    this.clearSelection();
    this.requestedPage.set(1);
    this.load(sameFacets && filters.search.trim() ? SEARCH_DELAY_MS : 0);
  }

  openPage(page: number): void {
    this.requestedPage.set(page);
    this.load();
  }

  changePageSize(size: number): void {
    this.requestedSize.set(size);
    this.openPage(1);
  }

  load(delay = 0): void {
    this.request?.unsubscribe();
    const scope = this.shopContext.scope();
    if (scope !== this.requestScope) {
      this.clearSelection();
      this.requestScope = scope;
    }
    this.resultScope.set(null);
    this.failed.set(false);
    this.pending.set(!!scope);
    if (!scope) return;

    const query: InventoryBatchPageQuery = {
      ...this.activeFilters(),
      pageNumber: this.requestedPage(),
      pageSize: this.requestedSize(),
    };
    const read = delay ? timer(delay).pipe(switchMap(() => this.inventory.getInventoryBatchPage(query, scope)))
      : this.inventory.getInventoryBatchPage(query, scope);
    this.request = read.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: page => {
        if (scope !== this.shopContext.scope()) return;
        this.applyPage(page, scope);
      },
      error: (error: unknown) => {
        if (scope !== this.shopContext.scope()) return;
        this.access.reportRefusal(error, scope);
        this.result.set(null);
        this.failed.set(true);
        this.pending.set(false);
      },
    });
  }

  updateSelection(ids: readonly string[]): void {
    const byId = new Map([...this.selectedRows(), ...this.batches()].map(row => [row.id, row]));
    this.selections.set(ids.flatMap(id => {
      const row = byId.get(id);
      return row && !row.isVoided ? [row] : [];
    }));
  }

  clearSelection(): void {
    this.selections.set([]);
  }

  clear(): void {
    this.request?.unsubscribe();
    this.resultScope.set(null);
    this.result.set(null);
    this.pending.set(false);
    this.clearSelection();
  }

  private applyPage(page: InventoryBatchPage, scope: ShopScope): void {
    const currentRows = new Map(page.items.map(row => [row.id, row]));
    this.selections.update(rows => rows.map(row => currentRows.get(row.id) ?? row).filter(row => !row.isVoided));
    this.result.set(page);
    this.requestedPage.set(page.pageNumber);
    this.requestedSize.set(page.pageSize);
    this.resultScope.set(scope);
    this.pending.set(false);
  }
}
