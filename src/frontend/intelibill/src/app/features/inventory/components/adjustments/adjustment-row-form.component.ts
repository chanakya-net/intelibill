import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  Output,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  type ValidationErrors,
  type ValidatorFn,
  FormBuilder,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { IbButtonDirective, IbDialogComponent } from '@intelibill/ui';
import { LucideCheck, LucideSearch, LucideX } from '@lucide/angular';

import type {
  AdjustmentRowDto,
  InventoryAdjustmentDirection,
  InventoryAdjustmentReason,
  InventoryBatchOption,
} from '../../services/inventory.models';
import { formatUtcIsoInstant } from '../../../../shared/utils/date-time.util';
import { nextComboboxIndex, scrollComboboxOptionIntoView } from '../../../../shared/utils/combobox-navigation.util';
import { InputValidators } from '../../../../shared/forms/input-validation';
import {
  type QuantityMessage,
  entryScaleOf,
  quantityPrecisionMessage,
} from '../../../../shared/quantity/quantity-messages';

interface SelectOption<T extends string> {
  readonly label: string;
  readonly value: T;
}

@Component({
  selector: 'app-adjustment-row-form',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    TranslocoPipe,
    IbDialogComponent,
    IbButtonDirective,
    LucideCheck,
    LucideSearch,
    LucideX,
  ],
  templateUrl: './adjustment-row-form.component.html',
  styleUrl: './adjustment-row-form.component.scss',
})
export class AdjustmentRowFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly translocoService = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() batchOptions: InventoryBatchOption[] = [];
  @Input() saving = false;
  @Output() readonly rowChange = new EventEmitter<AdjustmentRowDto>();
  @Output() readonly cancelled = new EventEmitter<void>();

  readonly batchSuggestions = signal<InventoryBatchOption[]>([]);
  readonly selectedBatch = signal<InventoryBatchOption | null>(null);
  readonly batchQuery = signal('');
  readonly batchMenuOpen = signal(false);
  readonly activeBatchIndex = signal(-1);
  private readonly adjustmentDirectionValue = signal<InventoryAdjustmentDirection>('Decrease');

  readonly selectedBatchDecreaseBlocked = computed(() => {
    const batch = this.selectedBatch();
    return !!batch && batch.quantity <= 0 && this.adjustmentDirectionValue() === 'Decrease';
  });

  private readonly decreaseReasonOptions: SelectOption<InventoryAdjustmentReason>[] = [
    { label: this.translate('inventory.adjustmentReason.damaged'), value: 'Damaged' },
    { label: this.translate('inventory.adjustmentReason.expired'), value: 'Expired' },
    { label: this.translate('inventory.adjustmentReason.stolen'), value: 'Stolen' },
    { label: this.translate('inventory.adjustmentReason.missingLost'), value: 'MissingLost' },
    {
      label: this.translate('inventory.adjustmentReason.stockCountCorrection'),
      value: 'StockCountCorrection',
    },
    { label: this.translate('inventory.adjustmentReason.otherLoss'), value: 'OtherLoss' },
  ];

  private readonly increaseReasonOptions: SelectOption<InventoryAdjustmentReason>[] = [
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
  ];

  readonly directionOptions = signal<SelectOption<InventoryAdjustmentDirection>[]>([
    { label: this.translate('inventory.adjustmentDirection.decrease'), value: 'Decrease' },
    { label: this.translate('inventory.adjustmentDirection.increase'), value: 'Increase' },
  ]);

  readonly adjustmentReasonOptions = computed<SelectOption<InventoryAdjustmentReason>[]>(() =>
    this.adjustmentDirectionValue() === 'Increase'
      ? this.increaseReasonOptions
      : this.decreaseReasonOptions,
  );

  readonly adjustmentForm = this.formBuilder.nonNullable.group({
    direction: ['Decrease' as InventoryAdjustmentDirection, [Validators.required]],
    reason: ['Damaged' as InventoryAdjustmentReason, [Validators.required]],
    quantity: [
      1,
      [Validators.required, Validators.min(0.001), InputValidators.maxFractionDigits(3)],
    ],
    performedAt: [null as Date | null],
    notes: [''],
  });

  ngOnInit(): void {
    this.batchSuggestions.set(this.batchOptions.slice(0, 15));

    this.adjustmentForm.controls.direction.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((direction) => {
        this.adjustmentDirectionValue.set(direction);
        const options =
          direction === 'Increase' ? this.increaseReasonOptions : this.decreaseReasonOptions;
        if (!options.some((option) => option.value === this.adjustmentForm.controls.reason.value)) {
          this.adjustmentForm.controls.reason.setValue(options[0].value);
        }
        this.updateQuantityValidators();
      });

    this.adjustmentForm.controls.reason.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.updateNotesValidators();
      });

    this.adjustmentForm.events
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.cdr.markForCheck());

    this.updateQuantityValidators();
    this.updateNotesValidators();
  }

  onBatchSearch(event: { query: string }): void {
    const query = event.query.trim().toLowerCase();
    const matches = this.batchOptions
      .filter(
        (opt) =>
          opt.itemName.toLowerCase().includes(query) ||
          opt.barcode.toLowerCase().includes(query) ||
          opt.batchNumber.toLowerCase().includes(query),
      )
      .slice(0, 15);
    this.batchSuggestions.set(matches);
    this.activeBatchIndex.set(-1);
  }

  onBatchInput(raw: string): void {
    this.batchQuery.set(raw);
    this.batchMenuOpen.set(true);
    this.onBatchSearch({ query: raw });
    if (!raw.trim()) {
      this.onBatchModelChange('');
    }
  }

  onBatchFocus(): void {
    this.onBatchSearch({ query: this.batchQuery() });
    this.batchMenuOpen.set(true);
  }

  onBatchBlur(): void {
    setTimeout(() => {
      this.batchMenuOpen.set(false);
      this.activeBatchIndex.set(-1);
      const selected = this.selectedBatch();
      this.batchQuery.set(selected ? selected.label : '');
    }, 150);
  }

  batchOptionId(index: number): string {
    return `adjustment-batch-option-${index}`;
  }

  activeBatchOptionId(): string | null {
    const index = this.activeBatchIndex();
    return this.batchMenuOpen() && index >= 0 && index < this.batchSuggestions().length
      ? this.batchOptionId(index)
      : null;
  }

  onBatchKeydown(event: KeyboardEvent): void {
    const suggestions = this.batchSuggestions();
    const isOpen = this.batchMenuOpen() && suggestions.length > 0;
    const next = nextComboboxIndex(event.key, this.activeBatchIndex(), suggestions.length, isOpen);
    if (next !== null) {
      event.preventDefault();
      if (!this.batchMenuOpen()) {
        this.batchMenuOpen.set(true);
      }
      this.activeBatchIndex.set(next);
      scrollComboboxOptionIntoView(
        this.batchOptionId(next),
        (event.currentTarget as Element | null)?.ownerDocument,
      );
      return;
    }
    if (event.key === 'Enter' && isOpen && this.activeBatchIndex() >= 0) {
      event.preventDefault();
      event.stopPropagation();
      this.onSelectBatch(suggestions[this.activeBatchIndex()]);
      return;
    }
    if (event.key === 'Escape' && isOpen) {
      event.preventDefault();
      event.stopPropagation();
      this.batchMenuOpen.set(false);
      this.activeBatchIndex.set(-1);
    }
  }

  onClearBatch(): void {
    this.onBatchModelChange(null);
    this.batchMenuOpen.set(false);
    this.activeBatchIndex.set(-1);
  }

  /** The refusal to show under the quantity: its unit and allowed decimals; null when the entry fits the item's unit. */
  quantityPrecisionError(): QuantityMessage | null {
    const batch = this.selectedBatch();
    if (!batch) {
      return null;
    }
    return quantityPrecisionMessage(
      this.adjustmentForm.controls.quantity.value,
      batch.uom || batch.itemName,
      batch.quantityScale,
      this.translocoService.getActiveLang(),
    );
  }

  onSelectBatch(batch: InventoryBatchOption): void {
    this.selectedBatch.set(batch);
    this.batchQuery.set(batch.label);
    this.batchMenuOpen.set(false);
    this.updateQuantityValidators();
  }

  onBatchModelChange(value: InventoryBatchOption | string | null): void {
    if (value && typeof value === 'object' && 'id' in value) {
      this.onSelectBatch(value);
      return;
    }

    if (value === null || value === '') {
      this.selectedBatch.set(null);
      this.batchQuery.set('');
      this.updateQuantityValidators();
    }
  }

  formatDateTimeInput(value: Date | null): string {
    if (!value || Number.isNaN(value.getTime())) {
      return '';
    }
    const year = value.getFullYear();
    const month = String(value.getMonth() + 1).padStart(2, '0');
    const day = String(value.getDate()).padStart(2, '0');
    const hours = String(value.getHours()).padStart(2, '0');
    const minutes = String(value.getMinutes()).padStart(2, '0');
    return `${year}-${month}-${day}T${hours}:${minutes}`;
  }

  onPerformedAtInput(raw: string): void {
    if (!raw.trim()) {
      this.adjustmentForm.controls.performedAt.setValue(null);
      return;
    }
    const parsed = new Date(raw);
    this.adjustmentForm.controls.performedAt.setValue(
      Number.isNaN(parsed.getTime()) ? null : parsed,
    );
  }

  onSave(): void {
    const batch = this.selectedBatch();
    if (!batch || this.adjustmentForm.invalid || this.saving) {
      return;
    }

    const formValue = this.adjustmentForm.getRawValue();
    const dto: AdjustmentRowDto = {
      batchId: batch.id,
      direction: formValue.direction,
      reason: formValue.reason,
      quantity: formValue.quantity,
      performedAt: this.toIsoTimestamp(formValue.performedAt),
      notes: this.nullable(formValue.notes),
    };

    this.rowChange.emit(dto);
  }

  onCancel(): void {
    this.cancelled.emit();
  }

  private updateQuantityValidators(): void {
    const validators: ValidatorFn[] = [
      Validators.required,
      Validators.min(0.001),
      InputValidators.maxFractionDigits(entryScaleOf(this.selectedBatch()?.quantityScale)),
      this.decreaseBlockedValidator(),
    ];
    const batch = this.selectedBatch();
    if (
      batch &&
      this.adjustmentForm.controls.direction.value === 'Decrease' &&
      batch.quantity > 0
    ) {
      validators.push(Validators.max(batch.quantity));
    }
    this.adjustmentForm.controls.quantity.setValidators(validators);
    this.adjustmentForm.controls.quantity.updateValueAndValidity({ emitEvent: false });
  }

  private updateNotesValidators(): void {
    const reason = this.adjustmentForm.controls.reason.value;
    const validators =
      reason === 'OtherLoss' || reason === 'OtherGain'
        ? InputValidators.requiredText(500)
        : InputValidators.optionalText(500);
    this.adjustmentForm.controls.notes.setValidators(validators);
    this.adjustmentForm.controls.notes.updateValueAndValidity({ emitEvent: false });
  }

  private decreaseBlockedValidator(): ValidatorFn {
    return (): ValidationErrors | null => {
      const batch = this.selectedBatch();
      return batch &&
        batch.quantity <= 0 &&
        this.adjustmentForm?.controls.direction.value === 'Decrease'
        ? { decreaseFromEmptyBatch: true }
        : null;
    };
  }

  private nullable(value: string | null | undefined): string | null {
    const normalized = value?.trim() ?? '';
    return normalized.length > 0 ? normalized : null;
  }

  private toIsoTimestamp(value: Date | null): string | null {
    return value ? formatUtcIsoInstant(value) : null;
  }

  private translate(key: string): string {
    return this.translocoService.translate(key);
  }
}
