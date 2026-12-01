import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  inject,
} from '@angular/core';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { IbButtonDirective, IbEmptyStateComponent, IbTagComponent } from '@intelibill/ui';
import {
  LucideAlertTriangle,
  LucideCheck,
  LucidePencil,
  LucidePrinter,
  LucideTrash,
  LucideX,
} from '@lucide/angular';

import { OPERATING_ACCESS_ERROR_KEYS } from '../../../billing/status/operating-access-hint.service';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import { BatchDraftStateService } from '../../services/batch-draft-state.service';
import type {
  AddInventoryBatchResponse,
  AddInventoryBatchSucceededRow,
} from '../../services/inventory.models';
import {
  InventoryInboundDraftRow,
  isPurchaseTaxModeConfirmed,
} from '../../../../core/storage/inventory-draft-indexeddb.service';

@Component({
  selector: 'app-batch-save-results',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbEmptyStateComponent,
    IbTagComponent,
    LucideAlertTriangle,
    LucideCheck,
    LucidePencil,
    LucidePrinter,
    LucideTrash,
    LucideX,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  templateUrl: './batch-save-results.component.html',
  styleUrl: './batch-save-results.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BatchSaveResultsComponent {
  private readonly draftState = inject(BatchDraftStateService);
  private readonly transloco = inject(TranslocoService);

  @Input() saveSummary: AddInventoryBatchResponse | null = null;
  @Input() isSaving = false;
  @Input() saveDisabled = false;
  @Input() highlightedRowId: string | null = null;

  @Output() readonly editRow = new EventEmitter<string>();
  @Output() readonly removeRow = new EventEmitter<string>();
  @Output() readonly clearAll = new EventEmitter<void>();
  @Output() readonly saveAll = new EventEmitter<void>();
  @Output() readonly printSuccessfulRows = new EventEmitter<
    readonly AddInventoryBatchSucceededRow[]
  >();

  recoveryRequired(): boolean {
    return this.draftState.hasInterruptedSubmission();
  }

  failedClientRowIds(): Set<string> {
    if (!this.saveSummary) {
      return new Set<string>();
    }
    return new Set(this.saveSummary.failed.map((row) => row.clientRowId));
  }

  failedRowErrorTextById(): Map<string, string> {
    if (!this.saveSummary) {
      return new Map<string, string>();
    }
    const entries = this.saveSummary.failed.map(
      (row) => [row.clientRowId, row.errors.map((error) => this.rowErrorText(error)).join(', ')] as const,
    );
    return new Map<string, string>(entries);
  }

  private rowErrorText(error: { code: string; description: string }): string {
    if (Object.hasOwn(OPERATING_ACCESS_ERROR_KEYS, error.code)) {
      return this.transloco.translate(OPERATING_ACCESS_ERROR_KEYS[error.code]);
    }
    return error.code === 'Inventory.QuantityPrecisionExceeded'
      ? this.transloco.translate('inventory.quantityPrecisionExceeded')
      : error.description;
  }

  needsPurchaseTaxConfirmation(row: InventoryInboundDraftRow): boolean {
    return !isPurchaseTaxModeConfirmed(row);
  }

  pendingRowInitials(name: string): string {
    const words = name.trim().split(/\s+/);
    if (words.length === 1) {
      return words[0].substring(0, 2).toUpperCase();
    }
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  pendingRowAvatarColor(name: string): string {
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
    for (let index = 0; index < name.length; index += 1) {
      hash = name.charCodeAt(index) + ((hash << 5) - hash);
    }
    return colors[Math.abs(hash) % colors.length];
  }

  pendingRows(): InventoryInboundDraftRow[] {
    return [...this.draftState.pendingRows()];
  }

  loadingDraft(): boolean {
    return this.draftState.loadingDraft();
  }

  hasSuccessfulRows(): boolean {
    return (this.saveSummary?.succeeded.length ?? 0) > 0;
  }

  onPrintSuccessfulRows(): void {
    if (!this.saveSummary || this.saveSummary.succeeded.length === 0) {
      return;
    }
    this.printSuccessfulRows.emit(this.saveSummary.succeeded);
  }
}
