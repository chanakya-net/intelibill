import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  OnInit,
  Output,
  ViewChild,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheck } from '@lucide/angular';
import { DatePickerModule } from 'primeng/datepicker';
import { InputGroupModule } from 'primeng/inputgroup';
import { InputGroupAddonModule } from 'primeng/inputgroupaddon';
import { InputNumberModule } from 'primeng/inputnumber';
import { SelectModule } from 'primeng/select';
import { filter, take } from 'rxjs/operators';

import type { LocalizedError } from '../../../core/i18n/api-error-message.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import {
  CURRENCY_ADDON_PT,
  CURRENCY_INPUT_GROUP_PT,
  CURRENCY_INPUT_NUMBER_PT,
} from '../../../shared/primeng-pt.config';
import { formatLocalIsoDate, parseDateOnlyAsLocalDate } from '../../../shared/utils/date-time.util';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { TillPendingActionsComponent } from '../../tills/components/till-pending-actions.component';
import { TillPostingFieldsComponent } from '../../tills/components/till-posting-fields.component';
import { ExpenseCategoryDto } from '../services/expense-category.service';
import {
  EXPENSE_TREATMENT_CHOICES,
  ExpenseDto,
  type ExpenseTreatment,
} from '../services/expense.service';
import { ExpensesFacade } from '../state/expenses.facade';

type PassThroughInput = Record<string, unknown> & {
  pcInputText?: { root?: Record<string, unknown> };
};

@Component({
  selector: 'app-correct-expense-overlay',
  standalone: true,
  imports: [
    DatePickerModule,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    InputGroupAddonModule,
    InputGroupModule,
    InputNumberModule,
    LucideCheck,
    ReactiveFormsModule,
    SelectModule,
    TillPendingActionsComponent,
    TillPostingFieldsComponent,
    TranslocoPipe,
  ],
  templateUrl: './correct-expense-overlay.component.html',
  styleUrl: './correct-expense-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorrectExpenseOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly expensesFacade = inject(ExpensesFacade);
  readonly access = inject(OperatingAccessHintService);

  readonly securityBlocked = computed(
    () => this.access.blockingMessage() === 'billing.status.suspension.enforcedSecurity',
  );
  readonly treatment = signal<ExpenseTreatment>('Unclassified');
  readonly treatmentChoices = EXPENSE_TREATMENT_CHOICES;

  readonly currencyGroupPt = CURRENCY_INPUT_GROUP_PT;
  readonly currencyAddonPt = CURRENCY_ADDON_PT;
  readonly currencyInputPt = CURRENCY_INPUT_NUMBER_PT;

  @Input({ required: true }) expenseId!: string;
  @Input({ required: true }) originalExpense!: ExpenseDto;
  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly categories = toSignal(this.expensesFacade.categories$, {
    initialValue: [] as readonly ExpenseCategoryDto[],
  });
  readonly selectableCategories = computed(() =>
    this.categories().filter(
      (category) => category.name.trim().toLowerCase() !== 'supplier payments',
    ),
  );
  readonly isSubmitting = toSignal(this.expensesFacade.submitting$, {
    initialValue: false,
  });
  readonly localizedError =
    this.expensesFacade.localizedError ?? signal<LocalizedError | undefined>(undefined);
  readonly serverError = toSignal(this.expensesFacade.error$, {
    initialValue: '',
  });

  @ViewChild(TillPostingFieldsComponent) tillFields!: TillPostingFieldsComponent;
  readonly tillError = signal('');
  readonly tillLocked = signal(false);

  readonly form = this.formBuilder.nonNullable.group({
    categoryName: ['', InputValidators.requiredText(100)],
    amount: [0, InputValidators.positiveNumber()],
    paidTo: ['', InputValidators.requiredText(255)],
    description: ['', InputValidators.optionalText(500)],
    expenseDate: [new Date(), [Validators.required]],
  });

  constructor() {
    this.expensesFacade.mutationStatus$
      .pipe(
        takeUntilDestroyed(),
        filter((status) => status.type === 'correct-expense' && status.succeeded === true),
        take(1),
      )
      .subscribe(() => {
        this.expensesFacade.clearMutationStatus();
        this.expensesFacade.refreshExpenses();
        this.closeRequested.emit();
      });
  }

  ngOnInit(): void {
    this.expensesFacade.clearError();
    this.expensesFacade.clearMutationStatus();
    this.expensesFacade.loadCategories();

    this.treatment.set(
      this.originalExpense.treatment ??
        (this.originalExpense.supplierLedgerEntryId ? 'SupplierSettlement' : 'Unclassified'),
    );
    this.form.patchValue({
      categoryName: this.originalExpense.categoryName,
      amount: this.originalExpense.amount,
      paidTo: this.originalExpense.paidTo,
      description: this.originalExpense.description ?? '',
      expenseDate: parseDateOnlyAsLocalDate(this.originalExpense.expenseDate),
    });
  }

  selectTreatment(event: Event): void {
    const choice = (event.target as HTMLSelectElement).value;
    if (this.treatmentChoices.some((t) => t === choice)) {
      this.treatment.set(choice as ExpenseTreatment);
    }
  }

  fieldError(field: string) {
    return this.localizedError()?.fieldErrors.find((error) => error.field === field);
  }

  controlInvalid(field: string): boolean {
    const control = this.form.get(field);
    return !!this.fieldError(field) || !!(control?.touched && control.invalid);
  }

  controlDescriptions(field: string, localId?: string): string | undefined {
    const control = this.form.get(field);
    return (
      [
        localId && control?.touched && control.invalid ? localId : '',
        this.fieldError(field) ? `correct-expense-overlay-${field}-error` : '',
      ]
        .filter(Boolean)
        .join(' ') || undefined
    );
  }

  controlInputPt(
    field: string,
    localId?: string,
    base: PassThroughInput = {},
  ): Record<string, unknown> {
    return {
      ...base,
      pcInputText: {
        ...base.pcInputText,
        root: {
          ...base.pcInputText?.root,
          'aria-invalid': this.controlInvalid(field) ? 'true' : undefined,
          'aria-describedby': this.controlDescriptions(field, localId),
        },
      },
    };
  }

  onTillLocked(locked: boolean): void {
    this.tillLocked.set(locked);
    if (locked) {
      this.form.disable({ emitEvent: false });
    } else {
      this.form.enable({ emitEvent: false });
    }
  }

  onClose(): void {
    if (this.tillLocked() || this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onSubmit(): void {
    if (this.tillLocked() || this.isSubmitting() || this.securityBlocked()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.expensesFacade.clearError();
    this.expensesFacade.clearMutationStatus();

    const raw = this.form.getRawValue();
    let tillFields: Record<string, unknown>;
    try {
      tillFields = this.tillFields.fields(
        Math.abs(Math.round(raw.amount * 100) - Math.round(this.originalExpense.amount * 100)) /
          100,
      );
    } catch {
      this.tillError.set('tills.evidenceRequired');
      return;
    }
    this.expensesFacade.correctExpense(this.expenseId, {
      ...tillFields,
      ...(this.treatment() === 'SupplierSettlement' ? {} : { treatment: this.treatment() }),
      categoryName: raw.categoryName.trim(),
      amount: raw.amount,
      paidTo: raw.paidTo.trim(),
      description: this.nullableTrimmed(raw.description),
      expenseDate: this.toIsoDate(raw.expenseDate),
    });
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }

  private toIsoDate(value: Date | string): string {
    if (typeof value === 'string') {
      return value;
    }
    return formatLocalIsoDate(value);
  }
}
