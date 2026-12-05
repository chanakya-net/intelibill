import { DatePipe, DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbCardComponent,
  IbDialogComponent,
  IbEmptyStateComponent,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbPaginationComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  IbToastService,
} from '@intelibill/ui';
import {
  LucideBan,
  LucideFunnelX,
  LucidePlus,
  LucideRefreshCw,
  LucideSearch,
  LucideSlidersHorizontal,
} from '@lucide/angular';
import { finalize, type Subscription } from 'rxjs';

import {
  formatLocalIsoDate,
  parseDateOnlyAsLocalDate,
} from '../../../../shared/utils/date-time.util';
import {
  AdjustmentRowDto,
  InventoryAdjustmentDirection,
  InventoryAdjustmentHistoryItem,
  InventoryAdjustmentHistoryQuery,
  InventoryAdjustmentReason,
  InventoryBatchDto,
  InventoryBatchOption,
} from '../../services/inventory.models';
import { InventoryService } from '../../services/inventory.service';
import { AuthService } from '../../../../core/auth/auth.service';
import { AdjustmentRowFormComponent } from '../../components/adjustments/adjustment-row-form.component';
import { AdjustmentSummaryComponent } from '../../components/adjustments/adjustment-summary.component';
import { InputValidators } from '../../../../shared/forms/input-validation';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import { hasProblemCode } from '../../../../shared/utils/problem-code.util';

interface SelectOption<T extends string | boolean> {
  readonly label: string;
  readonly value: T;
}

@Component({
  selector: 'app-inventory-adjustments-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
    PageSkeletonComponent,
    DecimalPipe,
    ReactiveFormsModule,
    TranslocoPipe,
    IbPageHeaderComponent,
    IbCardComponent,
    IbButtonDirective,
    IbDialogComponent,
    IbTagComponent,
    IbEmptyStateComponent,
    IbPaginationComponent,
    IbKbdComponent,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    LucideSlidersHorizontal,
    LucideFunnelX,
    LucideBan,
    AdjustmentRowFormComponent,
    AdjustmentSummaryComponent,
  ],
  templateUrl: './inventory-adjustments-page.component.html',
  styleUrl: './inventory-adjustments-page.component.scss',
})
export class InventoryAdjustmentsPageComponent {
  private readonly inventoryService = inject(InventoryService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly toast = inject(IbToastService);
  private readonly translocoService = inject(TranslocoService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly activeLanguage = toSignal(this.translocoService.langChanges$, {
    initialValue: this.translocoService.getActiveLang(),
  });
  private readonly authService = inject(AuthService);

  private historyRequest?: Subscription;
  private requestedHistoryPage = { pageNumber: 1, pageSize: 20 };

  readonly adjustments = signal<InventoryAdjustmentHistoryItem[]>([]);
  readonly batches = signal<InventoryBatchDto[]>([]);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly voidSaving = signal(false);
  readonly isAdjustmentDialogOpen = signal(false);
  readonly isVoidDialogOpen = signal(false);
  readonly totalCount = signal(0);
  readonly pageNumber = signal(this.requestedHistoryPage.pageNumber);
  readonly pageSize = signal(this.requestedHistoryPage.pageSize);
  readonly selectedAdjustment = signal<InventoryAdjustmentHistoryItem | null>(null);
  readonly fromDateValue = signal<Date | null>(null);
  readonly toDateValue = signal<Date | null>(null);
  readonly showMoreFilters = signal(false);
  private readonly filterDirection = signal<InventoryAdjustmentDirection | null>(null);

  readonly adjustmentSummaryRows = computed(() =>
    this.adjustments().map((adjustment) => ({
      batchId: adjustment.batchId,
      direction: adjustment.direction,
      reason: adjustment.reason,
      quantity: adjustment.quantity,
      performedAt: adjustment.performedAt,
      notes: adjustment.notes,
    })),
  );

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
  readonly canCreateAdjustments = computed(() =>
    ['owner', 'manager'].includes(this.activeShopRole().toLowerCase()),
  );
  readonly canVoidAdjustments = computed(() => this.activeShopRole().toLowerCase() === 'owner');

  readonly availableBatches = computed(() => this.batches().filter((batch) => !batch.isVoided));
  readonly totalPages = computed(() => Math.ceil(this.totalCount() / this.pageSize()));

  readonly adjustmentBatchOptions = computed<InventoryBatchOption[]>(() =>
    this.availableBatches().map((batch) => ({
      id: batch.id,
      label: `${batch.batchNumber} · ${batch.itemName}`,
      itemName: batch.itemName,
      batchNumber: batch.batchNumber,
      barcode: batch.barcode,
      quantity: batch.quantity,
      uom: batch.uom,
      quantityScale: batch.quantityScale,
    })),
  );

  readonly itemOptions = computed(() => {
    const seen = new Map<string, SelectOption<string>>();
    for (const batch of this.availableBatches()) {
      seen.set(batch.itemId, { label: batch.itemName, value: batch.itemId });
    }
    return [...seen.values()].sort((a, b) => a.label.localeCompare(b.label));
  });

  readonly batchOptions = computed(() =>
    this.availableBatches()
      .map((batch) => ({ label: `${batch.batchNumber} · ${batch.itemName}`, value: batch.id }))
      .sort((a, b) => a.label.localeCompare(b.label)),
  );

  readonly reasonOptionsByDirection = computed<{
    Decrease: SelectOption<InventoryAdjustmentReason>[];
    Increase: SelectOption<InventoryAdjustmentReason>[];
  }>(() => {
    this.activeLanguage();
    return {
      Decrease: [
        { label: this.translate('inventory.adjustmentReason.damaged'), value: 'Damaged' },
        { label: this.translate('inventory.adjustmentReason.expired'), value: 'Expired' },
        { label: this.translate('inventory.adjustmentReason.stolen'), value: 'Stolen' },
        { label: this.translate('inventory.adjustmentReason.missingLost'), value: 'MissingLost' },
        {
          label: this.translate('inventory.adjustmentReason.stockCountCorrection'),
          value: 'StockCountCorrection',
        },
        { label: this.translate('inventory.adjustmentReason.otherLoss'), value: 'OtherLoss' },
      ],
      Increase: [
        { label: this.translate('inventory.adjustmentReason.foundStock'), value: 'FoundStock' },
        {
          label: this.translate('inventory.adjustmentReason.stockCountCorrection'),
          value: 'StockCountCorrection',
        },
        {
          label: this.translate('inventory.adjustmentReason.returnRestockCorrection'),
          value: 'ReturnRestockCorrection',
        },
        { label: this.translate('inventory.adjustmentReason.otherGain'), value: 'OtherGain' },
      ],
    };
  });

  readonly directionOptions = computed<SelectOption<InventoryAdjustmentDirection>[]>(() => {
    this.activeLanguage();
    return [
      { label: this.translate('inventory.adjustmentDirection.decrease'), value: 'Decrease' },
      { label: this.translate('inventory.adjustmentDirection.increase'), value: 'Increase' },
    ];
  });

  readonly reasonOptions = computed<SelectOption<InventoryAdjustmentReason>[]>(() => {
    const direction = this.filterDirection();
    return direction === 'Increase'
      ? this.reasonOptionsByDirection().Increase
      : this.reasonOptionsByDirection().Decrease;
  });

  readonly filterForm = this.formBuilder.group({
    itemId: [''],
    batchId: [''],
    direction: [null as InventoryAdjustmentDirection | null],
    reason: [null as InventoryAdjustmentReason | null],
    from: [''],
    to: [''],
    includeVoided: [false],
  });

  private readonly filterValues = toSignal(this.filterForm.valueChanges, {
    initialValue: this.filterForm.getRawValue(),
  });

  readonly activeExtraFilterCount = computed(() => {
    const values = this.filterValues();
    let count = 0;
    if (values.batchId) {
      count += 1;
    }
    if (values.reason) {
      count += 1;
    }
    if (this.fromDateValue()) {
      count += 1;
    }
    if (this.toDateValue()) {
      count += 1;
    }
    return count;
  });

  readonly showVoidDetailsColumn = computed(
    () => Boolean(this.filterValues().includeVoided) || this.adjustments().some((item) => item.isVoided),
  );

  readonly selectedDirection = computed(() => this.filterValues().direction ?? null);

  setDirectionFilter(direction: InventoryAdjustmentDirection | null): void {
    this.filterForm.controls.direction.setValue(direction);
    this.onApplyFilters();
  }

  toggleMoreFilters(): void {
    this.showMoreFilters.update((open) => !open);
  }

  readonly voidForm = this.formBuilder.nonNullable.group({
    reason: ['', InputValidators.requiredText(500)],
  });

  constructor() {
    this.filterForm.controls.direction.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((direction) => this.filterDirection.set(direction));

    this.voidForm.events
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.cdr.markForCheck());

    this.shortcuts.registerMany(
      [
        {
          id: 'inventory-adjustments-new',
          keys: 'n',
          group: 'shell.shortcutGroups.screen',
          label: 'inventory.newAdjustment',
          enabled: () => this.canCreateAdjustments() && !this.isAdjustmentDialogOpen(),
          run: () => this.openNewAdjustment(),
        },
        {
          id: 'inventory-adjustments-refresh',
          keys: 'r',
          group: 'shell.shortcutGroups.screen',
          label: 'sales.offlineReconciliation.refresh',
          run: () => {
            this.loadHistory();
            this.loadBatches();
          },
        },
      ],
      this.destroyRef,
    );

    this.loadHistory();
    this.loadBatches();
  }

  loadHistory(
    pageNumber = this.requestedHistoryPage.pageNumber,
    pageSize = this.requestedHistoryPage.pageSize,
  ): void {
    this.historyRequest?.unsubscribe();
    this.requestedHistoryPage = { pageNumber, pageSize };
    this.loading.set(true);
    const filterValue = this.filterForm.getRawValue();
    const query: InventoryAdjustmentHistoryQuery = {
      pageNumber,
      pageSize,
      itemId: this.nullable(filterValue.itemId),
      batchId: this.nullable(filterValue.batchId),
      direction: filterValue.direction,
      reason: filterValue.reason,
      from: this.nullable(filterValue.from),
      to: this.nullable(filterValue.to),
      includeVoided: filterValue.includeVoided ?? false,
    };

    this.historyRequest = this.inventoryService
      .getAdjustmentHistory(query)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (response) => {
          this.adjustments.set([...response.items]);
          this.totalCount.set(response.totalCount);
          this.pageNumber.set(response.pageNumber);
          this.pageSize.set(response.pageSize);
          this.requestedHistoryPage = { pageNumber: response.pageNumber, pageSize: response.pageSize };
        },
        error: () => {
          this.requestedHistoryPage = { pageNumber: this.pageNumber(), pageSize: this.pageSize() };
          this.toast.show('danger', this.translate('inventory.loadAdjustmentsError'), undefined, 3500);
        },
      });
  }

  loadBatches(): void {
    this.inventoryService
      .getInventoryBatches()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (batches) => this.batches.set([...batches]),
        error: () =>
          this.toast.show(
            'danger',
            this.translate('inventory.loadBatchesError'),
            undefined,
            3500,
          ),
      });
  }

  onApplyFilters(): void {
    this.loadHistory(1);
  }

  onClearFilters(): void {
    this.filterForm.reset({
      itemId: '',
      batchId: '',
      direction: null,
      reason: null,
      from: '',
      to: '',
      includeVoided: false,
    });
    this.fromDateValue.set(null);
    this.toDateValue.set(null);
    this.loadHistory(1);
  }

  onFromDateChange(value: Date | null): void {
    this.fromDateValue.set(value);
    this.filterForm.patchValue({ from: value ? formatLocalIsoDate(value) : '' });
  }

  onToDateChange(value: Date | null): void {
    this.toDateValue.set(value);
    this.filterForm.patchValue({ to: value ? formatLocalIsoDate(value) : '' });
  }

  onFromDateInput(raw: string): void {
    const trimmed = raw.trim();
    if (!trimmed) {
      this.onFromDateChange(null);
      return;
    }
    const parsed = parseDateOnlyAsLocalDate(trimmed);
    this.onFromDateChange(Number.isNaN(parsed.getTime()) ? null : parsed);
  }

  onToDateInput(raw: string): void {
    const trimmed = raw.trim();
    if (!trimmed) {
      this.onToDateChange(null);
      return;
    }
    const parsed = parseDateOnlyAsLocalDate(trimmed);
    this.onToDateChange(Number.isNaN(parsed.getTime()) ? null : parsed);
  }

  formatDateInput(value: Date | null): string {
    return value ? formatLocalIsoDate(value) : '';
  }

  onPageChange(page: number): void {
    if (page < 1) {
      return;
    }
    this.loadHistory(page);
  }

  reasonLabel(reason: InventoryAdjustmentReason): string {
    const option = [
      ...this.reasonOptionsByDirection().Decrease,
      ...this.reasonOptionsByDirection().Increase,
    ].find((entry) => entry.value === reason);
    return option?.label ?? reason;
  }

  openNewAdjustment(): void {
    if (!this.canCreateAdjustments()) {
      return;
    }
    this.isAdjustmentDialogOpen.set(true);
  }

  onSaveAdjustment({ batchId, ...payload }: AdjustmentRowDto): void {
    if (this.saving()) {
      return;
    }
    this.saving.set(true);
    this.inventoryService
      .adjustInventoryBatch(batchId, payload)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          this.toast.show('success', this.translate('inventory.batchAdjusted'), undefined, 3000);
          this.isAdjustmentDialogOpen.set(false);
          this.loadHistory(1);
          this.loadBatches();
        },
        error: (err) => {
          const detail = hasProblemCode(err, 'Inventory.QuantityPrecisionExceeded')
            ? this.translate('inventory.quantityPrecisionExceeded')
            : err.error?.detail || this.translate('inventory.adjustBatchError');
          this.toast.show('danger', this.translate('common.error'), detail);
        },
      });
  }

  canVoidAdjustment(adjustment: InventoryAdjustmentHistoryItem): boolean {
    return this.canVoidAdjustments() && !adjustment.isVoided;
  }

  onOpenVoidAdjustment(adjustment: InventoryAdjustmentHistoryItem): void {
    if (!this.canVoidAdjustment(adjustment)) {
      return;
    }
    this.selectedAdjustment.set(adjustment);
    this.voidForm.reset({ reason: '' });
    this.isVoidDialogOpen.set(true);
  }

  onSaveVoidAdjustment(): void {
    const adjustment = this.selectedAdjustment();
    if (!adjustment || this.voidForm.invalid || this.voidSaving()) {
      this.voidForm.markAllAsTouched();
      return;
    }

    this.voidSaving.set(true);
    this.inventoryService
      .voidAdjustment(adjustment.adjustmentId, {
        reason: this.voidForm.controls.reason.value.trim(),
      })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.voidSaving.set(false)),
      )
      .subscribe({
        next: () => {
          this.toast.show(
            'success',
            this.translate('inventory.adjustmentVoided'),
            undefined,
            3000,
          );
          this.isVoidDialogOpen.set(false);
          this.selectedAdjustment.set(null);
          this.loadHistory(1);
        },
        error: (err) => {
          const detail =
            err.error?.detail || this.translate('inventory.voidAdjustmentError');
          this.toast.show('danger', this.translate('common.error'), detail);
        },
      });
  }

  private nullable(value: string | null | undefined): string | null {
    const normalized = value?.trim() ?? '';
    return normalized.length > 0 ? normalized : null;
  }

  private translate(key: string): string {
    return this.translocoService.translate(key);
  }
}
