import { DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  HostListener,
  Input,
  Output,
  inject,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbEmptyStateComponent,
  IbPaginationComponent,
  IbTagComponent,
} from '@intelibill/ui';
import {
  LucideCalculator,
  LucideDynamicIcon,
  LucideEllipsisVertical,
  type LucideIconData,
  LucidePencil,
  LucidePrinter,
  LucideReceipt,
  LucideSlidersHorizontal,
  LucideTrash,
} from '@lucide/angular';

import { BatchDispositionDialogComponent } from '../../../expiry/components/batch-disposition-dialog.component';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import { expiryStatusKey } from '../../../expiry/services/expiry-policy-evaluator';
import type { InventoryBatchDto } from '../../services/inventory.models';

export interface BatchTableAction {
  action: 'edit' | 'adjust' | 'count' | 'correctCost' | 'void' | 'printLabels' | 'refresh';
  batchId: string;
}

export interface BatchRowMenuItem {
  readonly id: BatchTableAction['action'];
  readonly label: string;
  readonly icon: LucideIconData;
  readonly disabled: boolean;
  readonly command: (event?: unknown) => void;
}

export interface RowMenuHandle {
  visible?: boolean;
  target?: EventTarget | null;
  toggle(event: MouseEvent): void;
  hide(): void;
  show(event: { currentTarget: EventTarget | null }): void;
}

@Component({
  selector: 'app-batches-table',
  standalone: true,
  imports: [
    BatchDispositionDialogComponent,
    RouterLink,
    DecimalPipe,
    IbButtonDirective,
    IbEmptyStateComponent,
    IbPaginationComponent,
    IbTagComponent,
    LucideDynamicIcon,
    LucideEllipsisVertical,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  templateUrl: './batches-table.component.html',
  styleUrl: './batches-table.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BatchesTableComponent {
  dispositionBatch: InventoryBatchDto | null = null;
  readonly expiryStatusKey = expiryStatusKey;
  private readonly translocoService = inject(TranslocoService);

  @Input({ required: true }) batches: InventoryBatchDto[] = [];
  @Input() loading = false;
  @Input() canCorrectReceiptCost = false;
  @Input() set selectedBatchIds(value: readonly string[] | null | undefined) {
    this._selectedBatchIds = value ?? [];
    this.selectedBatchIdSet = new Set(this._selectedBatchIds);
  }
  get selectedBatchIds(): readonly string[] {
    return this._selectedBatchIds;
  }

  @Output() batchClicked = new EventEmitter<string>();
  @Output() batchAction = new EventEmitter<BatchTableAction>();
  @Output() selectionChange = new EventEmitter<readonly string[]>();

  readonly pageSize = 10;
  readonly currentPage = signal(1);
  readonly openMenuBatchId = signal<string | null>(null);

  private _selectedBatchIds: readonly string[] = [];
  private selectedBatchIdSet = new Set<string>();
  rowMenuItems: BatchRowMenuItem[] = [];
  private pendingRowMenu: { menu: RowMenuHandle; target: EventTarget | null } | null = null;

  get pagedBatches(): InventoryBatchDto[] {
    const start = (this.currentPage() - 1) * this.pageSize;
    return this.batches.slice(start, start + this.pageSize);
  }

  @HostListener('document:click')
  onDocumentClick(): void {
    if (this.openMenuBatchId() !== null) {
      this.openMenuBatchId.set(null);
    }
  }

  toggleBatchMenu(event: MouseEvent, batch: InventoryBatchDto): void {
    event.stopPropagation();
    if (this.openMenuBatchId() === batch.id) {
      this.openMenuBatchId.set(null);
      return;
    }
    this.rowMenuItems = this.rowActionItems(batch);
    this.openMenuBatchId.set(batch.id);
  }

  runMenuItem(item: BatchRowMenuItem): void {
    this.openMenuBatchId.set(null);
    item.command();
  }

  openRowActions(event: MouseEvent, menu: RowMenuHandle, batch: InventoryBatchDto): void {
    event.stopPropagation();
    this.rowMenuItems = this.rowActionItems(batch);
    if (this.pendingRowMenu || (menu.visible && menu.target !== event.currentTarget)) {
      this.pendingRowMenu = { menu, target: event.currentTarget };
      menu.hide();
      return;
    }
    menu.toggle(event);
  }

  onRowMenuHidden(): void {
    const pending = this.pendingRowMenu;
    this.pendingRowMenu = null;
    pending?.menu.show({ currentTarget: pending.target });
  }

  selectedReceiptLots(): InventoryBatchDto[] {
    return this.batches.filter((x) => this.selectedBatchIdSet.has(x.id) && !!x.receiptValueId);
  }

  selectedSupplierLots(): boolean {
    const lots = this.selectedReceiptLots();
    return (
      lots.length > 0 &&
      lots.every((x) => x.supplierId === lots[0].supplierId) &&
      !!lots[0].supplierId
    );
  }

  selectedReceiptIds(): string {
    return this.selectedReceiptLots()
      .map((x) => x.receiptValueId)
      .join(',');
  }

  onRowAction(action: BatchTableAction['action'], batchId: string): void {
    this.batchAction.emit({ action, batchId });
  }

  rowActionItems(batch: InventoryBatchDto): BatchRowMenuItem[] {
    return [
      this.rowActionItem('printLabels', 'inventory.printLabels', LucidePrinter.icon, batch),
      this.rowActionItem('adjust', 'inventory.adjustBatch', LucideSlidersHorizontal.icon, batch),
      this.rowActionItem('count', 'inventory.countStock', LucideCalculator.icon, batch),
      this.rowActionItem('edit', 'inventory.editPricesAndDetails', LucidePencil.icon, batch),
      ...(this.canCorrectReceiptCost && !batch.isVoided
        ? [
            this.rowActionItem(
              'correctCost',
              'inventory.correctReceiptCost',
              LucideReceipt.icon,
              batch,
            ),
          ]
        : []),
      this.rowActionItem('void', 'common.void', LucideTrash.icon, batch),
    ];
  }

  onRowSelectionCheckbox(batch: InventoryBatchDto, event: Event): void {
    const checked = (event.target as HTMLInputElement | null)?.checked ?? false;
    this.onRowSelectionChange(batch, checked);
  }

  onSelectAllCheckbox(event: Event): void {
    const checked = (event.target as HTMLInputElement | null)?.checked ?? false;
    this.onSelectAllChange(checked);
  }

  onRowSelectionChange(batch: InventoryBatchDto, selected: boolean): void {
    if (batch.isVoided) {
      return;
    }
    const nextSelection = new Set(this.selectedBatchIds);
    if (selected) {
      nextSelection.add(batch.id);
    } else {
      nextSelection.delete(batch.id);
    }
    this.selectionChange.emit([...nextSelection]);
  }

  onSelectAllChange(selected: boolean): void {
    const selectableIds = this.batches.filter((batch) => !batch.isVoided).map((batch) => batch.id);
    this.selectionChange.emit(selected ? selectableIds : []);
  }

  isBatchSelected(batchId: string): boolean {
    return this.selectedBatchIdSet.has(batchId);
  }

  isAllSelectableSelected(): boolean {
    const selectableIds = this.batches.filter((batch) => !batch.isVoided).map((batch) => batch.id);
    return (
      selectableIds.length > 0 &&
      selectableIds.every((batchId) => this.selectedBatchIdSet.has(batchId))
    );
  }

  hasSelectableBatches(): boolean {
    return this.batches.some((batch) => !batch.isVoided);
  }

  onRowSelect(batch: InventoryBatchDto | null | undefined): void {
    if (!batch || batch.isVoided) {
      return;
    }
    this.batchClicked.emit(batch.id);
  }

  productInitials(name: string): string {
    const words = name.trim().split(/\s+/);
    if (words.length === 1) {
      return words[0].slice(0, 2).toUpperCase();
    }
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  productAvatarColor(name: string): string {
    const colors = [
      '#b45309',
      '#0369a1',
      '#047857',
      '#7c3aed',
      '#be123c',
      '#c2410c',
      '#0f766e',
      '#1d4ed8',
    ];
    let hash = 0;
    for (let i = 0; i < name.length; i++) {
      hash = name.charCodeAt(i) + ((hash << 5) - hash);
    }
    return colors[Math.abs(hash) % colors.length];
  }

  private rowActionItem(
    action: BatchTableAction['action'],
    labelKey: string,
    icon: LucideIconData,
    batch: InventoryBatchDto,
  ): BatchRowMenuItem {
    return {
      id: action,
      label: this.translocoService.translate(labelKey),
      icon,
      disabled: batch.isVoided,
      command: () => this.onRowAction(action, batch.id),
    };
  }
}
