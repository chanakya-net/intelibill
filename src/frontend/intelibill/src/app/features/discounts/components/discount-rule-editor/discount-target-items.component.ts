import {
  type OnDestroy,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  Output,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideSearch, LucideX } from '@lucide/angular';
import { EMPTY, Subject, catchError, debounceTime, finalize, of, switchMap, takeUntil } from 'rxjs';

import { DateOnlyPipe } from '../../../../shared/pipes/date-only.pipe';
import type { AvailableBatchDto } from '../../../inventory/services/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory.service';

@Component({
  selector: 'app-discount-target-items',
  standalone: true,
  imports: [ReactiveFormsModule, TranslocoPipe, IbButtonDirective, LucideSearch, LucideX, DateOnlyPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './discount-target-items.component.html',
  styleUrl: './discount-target-items.component.scss',
})
export class DiscountTargetItemsComponent implements OnDestroy {
  private readonly destroy$ = new Subject<void>();
  private readonly batchSearch$ = new Subject<string>();
  private readonly formBuilder = inject(FormBuilder);
  private readonly inventoryService = inject(InventoryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() set selectedItemIds(value: readonly string[]) {
    const selectedId = value[0] ?? '';
    this.form.controls.inventoryBatchId.setValue(selectedId, { emitEvent: false });
    if (selectedId) {
      this.batchSearchTerm.set(selectedId);
      this.selectedBatchLabel.set(selectedId);
    } else {
      this.batchSearchTerm.set('');
      this.selectedBatchLabel.set('');
    }
  }

  @Output() readonly selectionChange = new EventEmitter<readonly string[]>();

  readonly batchSearchTerm = signal('');
  readonly batchSearchResults = signal<readonly AvailableBatchDto[]>([]);
  readonly batchSearchNoResults = signal(false);
  readonly batchSearchError = signal('');
  readonly selectedBatchLabel = signal('');
  readonly searchLoading = signal(false);
  readonly batchSearchMinCharsRequired = signal(true);

  readonly form = this.formBuilder.nonNullable.group({
    inventoryBatchId: this.formBuilder.nonNullable.control('', [Validators.required, Validators.maxLength(64)]),
  });

  constructor() {
    this.form.events.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.cdr.markForCheck());

    this.batchSearch$
      .pipe(
        debounceTime(300),
        switchMap((searchTerm) => {
          const trimmed = searchTerm.trim();
          this.batchSearchMinCharsRequired.set(trimmed.length < 3);
          this.batchSearchError.set('');

          if (trimmed.length < 3) {
            this.batchSearchResults.set([]);
            this.batchSearchNoResults.set(false);
            this.searchLoading.set(false);
            return EMPTY;
          }

          this.searchLoading.set(true);
          this.batchSearchNoResults.set(false);
          this.form.controls.inventoryBatchId.setValue('');
          return this.inventoryService.getAvailableBatchesBySearchTerm(trimmed).pipe(
            catchError(() => {
              this.batchSearchResults.set([]);
              this.batchSearchNoResults.set(false);
              this.batchSearchError.set('discounts.errors.batchSearchFailed');
              return of(null);
            }),
            finalize(() => this.searchLoading.set(false)),
            takeUntil(this.destroy$),
          );
        }),
        takeUntil(this.destroy$),
      )
      .subscribe({
        next: (batches) => {
          if (batches === null) {
            return;
          }
          if (batches.length === 1) {
            this.batchSearchResults.set([]);
            this.batchSearchNoResults.set(false);
            this.onSelectBatch(batches[0]);
            return;
          }

          if (batches.length === 0) {
            this.batchSearchResults.set([]);
            this.batchSearchNoResults.set(true);
            this.form.controls.inventoryBatchId.setValue('');
            this.selectedBatchLabel.set('');
            this.selectionChange.emit([]);
            return;
          }

          this.batchSearchResults.set(batches);
          this.batchSearchNoResults.set(false);
        },
      });
  }

  isValid(): boolean {
    return this.form.valid;
  }

  markAllAsTouched(): void {
    this.form.markAllAsTouched();
    this.cdr.markForCheck();
  }

  ngOnDestroy(): void {
    this.destroy$.next();
    this.destroy$.complete();
  }

  onBatchSearchInput(event: Event): void {
    const input = event.target as HTMLInputElement | null;
    if (input) {
      this.onBatchSearchTermChange(input.value);
    }
  }

  onBatchSearchTermChange(rawValue: string): void {
    const searchTerm = rawValue;
    this.batchSearchTerm.set(searchTerm);
    const selectedLabel = this.selectedBatchLabel();

    if (selectedLabel && searchTerm.trim() !== selectedLabel.trim()) {
      this.form.controls.inventoryBatchId.setValue('');
      this.selectedBatchLabel.set('');
      this.selectionChange.emit([]);
    }

    this.batchSearch$.next(searchTerm);
  }

  onSelectBatch(batch: AvailableBatchDto): void {
    this.form.controls.inventoryBatchId.setValue(batch.inventoryBatchId);
    this.batchSearchTerm.set(`${batch.itemName} · ${batch.batchNumber}`);
    this.selectedBatchLabel.set(`${batch.itemName} · ${batch.batchNumber}`);
    this.batchSearchResults.set([]);
    this.batchSearchNoResults.set(false);
    this.selectionChange.emit([batch.inventoryBatchId]);
  }

  clearBatchSearch(): void {
    this.batchSearchResults.set([]);
    this.batchSearchNoResults.set(false);
    this.batchSearchError.set('');
    this.onBatchSearchTermChange('');
  }

  isControlInvalid(): boolean {
    const control = this.form.controls.inventoryBatchId;
    return control.touched && control.invalid;
  }
}
