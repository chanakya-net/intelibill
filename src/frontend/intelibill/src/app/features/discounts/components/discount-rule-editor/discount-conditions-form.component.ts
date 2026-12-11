import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  Output,
  computed,
  inject,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideTag } from '@lucide/angular';

import { InputValidators } from '../../../../shared/forms/input-validation';
import type { DiscountRuleType } from '../../services/discount.service';

export type DiscountEditorMode = 'create' | 'edit';

export interface DiscountConditions {
  readonly ruleType: DiscountRuleType;
  readonly name: string;
  readonly description: string | null;
  readonly percentage: number;
  readonly thresholdAmount: number | null;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly belowCostConfirmed: boolean;
  readonly belowCostConfirmationReason: string;
  readonly disabledReason: string;
}

interface SelectOption<T> {
  readonly label: string;
  readonly value: T;
}

const createDefaultConditions = (): DiscountConditions => ({
  ruleType: 'BatchPercentage',
  name: '',
  description: null,
  percentage: 10,
  thresholdAmount: null,
  startsAt: '',
  endsAt: '',
  belowCostConfirmed: false,
  belowCostConfirmationReason: '',
  disabledReason: '',
});

@Component({
  selector: 'app-discount-conditions-form',
  standalone: true,
  imports: [ReactiveFormsModule, TranslocoPipe, LucideTag],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './discount-conditions-form.component.html',
  styleUrl: './discount-conditions-form.component.scss',
})
export class DiscountConditionsFormComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly transloco = inject(TranslocoService);
  private readonly cdr = inject(ChangeDetectorRef);
  private suppressConditionEmit = false;

  @Input() set initialConditions(value: DiscountConditions | null) {
    this.applyInitialConditions(value ?? createDefaultConditions());
  }

  @Input() mode: DiscountEditorMode = 'create';
  @Input() shouldShowBelowCostReason = false;

  @Output() readonly conditionsChange = new EventEmitter<DiscountConditions>();

  readonly form = this.formBuilder.nonNullable.group({
    ruleType: this.formBuilder.nonNullable.control<DiscountRuleType>('BatchPercentage', [Validators.required]),
    name: this.formBuilder.nonNullable.control('', InputValidators.requiredText(200)),
    description: this.formBuilder.nonNullable.control(''),
    percentage: this.formBuilder.nonNullable.control(10, [
      Validators.required,
      Validators.min(0.01),
      Validators.max(100),
    ]),
    thresholdAmount: this.formBuilder.control<number | null>(null),
    startsAt: this.formBuilder.control<Date | null>(null),
    endsAt: this.formBuilder.control<Date | null>(null),
    belowCostConfirmed: this.formBuilder.nonNullable.control(false),
    belowCostConfirmationReason: this.formBuilder.nonNullable.control(''),
    disabledReason: this.formBuilder.nonNullable.control(''),
  });

  private readonly activeLanguage = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });
  private readonly ruleTypeOptionKeys: SelectOption<DiscountRuleType>[] = [
    { label: 'discounts.editor.ruleType.batchPercentage', value: 'BatchPercentage' },
    { label: 'discounts.editor.ruleType.salePercentage', value: 'SalePercentage' },
    { label: 'discounts.editor.ruleType.saleThresholdPercentage', value: 'SaleThresholdPercentage' },
  ];
  readonly ruleTypeOptions = computed(() => {
    this.activeLanguage();
    return this.ruleTypeOptionKeys.map((option) => ({
      ...option,
      label: this.transloco.translate(option.label),
    }));
  });

  private readonly ruleType = toSignal(this.form.controls.ruleType.valueChanges, {
    initialValue: this.form.controls.ruleType.value,
  });
  readonly isBatchRule = computed(() => this.ruleType() === 'BatchPercentage');
  readonly isThresholdRule = computed(() => this.ruleType() === 'SaleThresholdPercentage');

  constructor() {
    this.form.events.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.cdr.markForCheck());

    this.form.controls.ruleType.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.syncDynamicValidators());

    this.form.controls.belowCostConfirmed.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.syncDynamicValidators());

    this.form.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.emitConditions());
    this.syncDynamicValidators();
  }

  isValid(): boolean {
    return this.form.valid;
  }

  markAllAsTouched(): void {
    this.form.markAllAsTouched();
    this.cdr.markForCheck();
  }

  isControlInvalid(control: keyof typeof this.form.controls): boolean {
    const field = this.form.controls[control];
    return field.touched && field.invalid;
  }

  dateTimeInputValue(control: 'startsAt' | 'endsAt'): string {
    return this.formatDateTimeInput(this.form.controls[control].value);
  }

  onDateTimeInput(control: 'startsAt' | 'endsAt', event: Event): void {
    const raw = (event.target as HTMLInputElement | null)?.value ?? '';
    this.form.controls[control].setValue(this.parseDateTimeInput(raw));
    this.form.controls[control].markAsDirty();
  }

  private applyInitialConditions(next: DiscountConditions): void {
    this.suppressConditionEmit = true;
    this.form.reset(
      {
        ruleType: next.ruleType,
        name: next.name,
        description: next.description ?? '',
        percentage: next.percentage,
        thresholdAmount: next.thresholdAmount,
        startsAt: this.parseDateTimeInput(next.startsAt),
        endsAt: this.parseDateTimeInput(next.endsAt),
        belowCostConfirmed: next.belowCostConfirmed,
        belowCostConfirmationReason: next.belowCostConfirmationReason,
        disabledReason: next.disabledReason,
      },
      { emitEvent: false },
    );
    this.suppressConditionEmit = false;
    this.syncDynamicValidators();
    this.cdr.markForCheck();
  }

  private emitConditions(): void {
    if (this.suppressConditionEmit) {
      return;
    }
    this.conditionsChange.emit(this.buildConditions());
  }

  private buildConditions(): DiscountConditions {
    const name = this.form.controls.name.value.trim();
    const description = this.form.controls.description.value.trim();
    return {
      ruleType: this.form.controls.ruleType.value,
      name,
      description: description.length > 0 ? description : null,
      percentage: Number(this.form.controls.percentage.value),
      thresholdAmount:
        this.form.controls.thresholdAmount.value === null
          ? null
          : Number(this.form.controls.thresholdAmount.value),
      startsAt: this.formatDateTimeInput(this.form.controls.startsAt.value),
      endsAt: this.formatDateTimeInput(this.form.controls.endsAt.value),
      belowCostConfirmed: this.form.controls.belowCostConfirmed.value,
      belowCostConfirmationReason: this.form.controls.belowCostConfirmationReason.value.trim(),
      disabledReason: this.form.controls.disabledReason.value.trim(),
    };
  }

  private syncDynamicValidators(): void {
    const thresholdAmount = this.form.controls.thresholdAmount;
    const confirmationReason = this.form.controls.belowCostConfirmationReason;

    if (this.form.controls.ruleType.value === 'SaleThresholdPercentage') {
      thresholdAmount.setValidators([Validators.required, Validators.min(0.01)]);
    } else {
      thresholdAmount.clearValidators();
    }

    confirmationReason.setValidators([Validators.maxLength(500)]);

    thresholdAmount.updateValueAndValidity({ emitEvent: false });
    confirmationReason.updateValueAndValidity({ emitEvent: false });
  }

  private parseDateTimeInput(value: string): Date | null {
    const trimmed = value.trim();
    if (!trimmed) {
      return null;
    }
    const date = new Date(trimmed);
    return Number.isNaN(date.getTime()) ? null : date;
  }

  private formatDateTimeInput(value: Date | null): string {
    if (!value) {
      return '';
    }
    const pad = (part: number) => String(part).padStart(2, '0');
    const datePart = `${value.getFullYear()}-${pad(value.getMonth() + 1)}-${pad(value.getDate())}`;
    return `${datePart}T${pad(value.getHours())}:${pad(value.getMinutes())}`;
  }
}
