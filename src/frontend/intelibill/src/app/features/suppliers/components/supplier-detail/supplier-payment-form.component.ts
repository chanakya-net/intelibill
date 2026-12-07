import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  ViewChild,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import {
  PaymentSettlementPreviewService,
  canSubmitPayment,
  shopPaymentDate,
} from '../../../../core/services/payment-settlement-preview.service';
import { LocaleMoneyPipe } from '../../../../shared/pipes/locale-money.pipe';
import { formatLocalIsoDate, parseDateOnlyAsLocalDate } from '../../../../shared/utils/date-time.util';
import { TillPendingActionsComponent } from '../../../tills/components/till-pending-actions.component';
import { TillPostingFieldsComponent } from '../../../tills/components/till-posting-fields.component';
import type { MakePaymentRequest } from '../../services/supplier-ledger.service';

@Component({
  selector: 'app-supplier-payment-form',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    TranslocoPipe,
    LocaleMoneyPipe,
    IbButtonDirective,
    IbErrorBannerComponent,
    TillPendingActionsComponent,
    TillPostingFieldsComponent,
  ],
  templateUrl: './supplier-payment-form.component.html',
  styleUrl: './supplier-payment-form.component.scss',
})
export class SupplierPaymentFormComponent {
  readonly targetId = input('');
  readonly submitting = input(false);
  readonly serverError = input<string | null>(null);
  @Input() maxDate = parseDateOnlyAsLocalDate(shopPaymentDate());

  @Output() readonly paymentSubmitted = new EventEmitter<MakePaymentRequest>();
  @Output() readonly cancelled = new EventEmitter<void>();

  @ViewChild(TillPostingFieldsComponent) tillFields!: TillPostingFieldsComponent;
  readonly tillError = signal('');
  readonly tillLocked = signal(false);

  readonly form = new FormGroup({
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(0.01)]),
    paymentDate: new FormControl<Date>(parseDateOnlyAsLocalDate(shopPaymentDate()), {
      nonNullable: true,
      validators: [Validators.required],
    }),
    notes: new FormControl<string>('', {
      nonNullable: true,
      validators: [Validators.maxLength(500)],
    }),
  });

  private readonly amount = toSignal(this.form.controls.amount.valueChanges, {
    initialValue: null,
  });
  private readonly paymentDate = toSignal(this.form.controls.paymentDate.valueChanges, {
    initialValue: this.form.controls.paymentDate.value,
  });
  private readonly refresh = signal(0);

  readonly settlementPreview = inject(PaymentSettlementPreviewService).watch(
    'Supplier',
    this.targetId,
    computed(() => {
      const date = this.paymentDate();
      return date ? formatLocalIsoDate(date) : '';
    }),
    computed(() => ({
      refresh: this.refresh(),
      submitting: this.submitting(),
      error: this.serverError(),
    })),
  );
  private readonly entered = signal<Readonly<Record<string, number>>>({});
  readonly targets = computed(() => {
    const preview = this.settlementPreview();
    return preview.status === 'ready' ? preview.targets ?? [] : [];
  });
  readonly credit = computed(() => {
    const preview = this.settlementPreview();
    return preview.status === 'ready' ? preview.credit ?? 0 : 0;
  });
  readonly unbilled = computed(() => {
    const preview = this.settlementPreview();
    return preview.status === 'ready' ? preview.unbilled ?? 0 : 0;
  });
  readonly allocations = computed(() => this.targets().flatMap(target => {
    const amount = this.entered()[target.id] ?? 0;
    return amount > 0 ? [{ targetId: target.id, targetType: target.type, amount }] : [];
  }));
  readonly allocationsValid = computed(() => {
    const values = this.entered();
    const cents = (amount: number) => Math.round(amount * 100);
    return this.targets().every(target => {
      const value = values[target.id] ?? 0;
      return Number.isFinite(value) && value >= 0 && value === cents(value) / 100 && value <= target.open;
    }) && this.allocations().reduce((sum, value) => sum + cents(value.amount), 0) <= cents(this.amount() ?? 0);
  });

  setAllocation(id: string, value: string): void {
    this.entered.update(previous => ({ ...previous, [id]: Number(value) }));
  }

  readonly settlementLimit = computed(() => {
    const preview = this.settlementPreview();
    return preview.status === 'ready' ? preview.limit : null;
  });
  readonly paymentAllowed = computed(() =>
    this.allocationsValid() && canSubmitPayment(this.settlementPreview(), this.amount() ?? 0),
  );

  paymentDateInputValue(): string {
    const value = this.form.controls.paymentDate.value as Date | string | null;
    if (value instanceof Date && !Number.isNaN(value.getTime())) {
      return formatLocalIsoDate(value);
    }
    return typeof value === 'string' ? value : '';
  }

  maxDateInputValue(): string | null {
    return this.maxDate instanceof Date && !Number.isNaN(this.maxDate.getTime())
      ? formatLocalIsoDate(this.maxDate)
      : null;
  }

  onPaymentDateInput(event: Event): void {
    const raw = (event.target as HTMLInputElement | null)?.value ?? '';
    this.form.controls.paymentDate.setValue(
      raw ? parseDateOnlyAsLocalDate(raw) : (null as unknown as Date),
    );
    this.form.controls.paymentDate.markAsDirty();
  }

  onTillLocked(locked: boolean): void {
    this.tillLocked.set(locked);
    if (locked) {
      this.form.disable({ emitEvent: false });
    } else {
      this.form.enable({ emitEvent: false });
    }
  }

  refreshSettlementPreview(): void {
    this.refresh.update((revision) => revision + 1);
  }

  onCancel(): void {
    if (this.tillLocked() || this.submitting()) {
      return;
    }
    this.cancelled.emit();
  }

  onSubmit(): void {
    if (this.tillLocked() || this.submitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    if (!this.paymentAllowed()) {
      return;
    }

    const paymentDate = this.form.controls.paymentDate.value;
    let tillFields;
    try {
      const { tenderLine: _expenseOnlyTender, ...paymentFields } = this.tillFields.fields(
        this.form.controls.amount.value!,
      );
      void _expenseOnlyTender;
      tillFields = paymentFields;
    } catch {
      this.tillError.set('tills.evidenceRequired');
      return;
    }

    this.paymentSubmitted.emit({
      ...tillFields,
      ...(this.allocations().length ? { allocations: this.allocations() } : {}),
      amount: this.form.controls.amount.value!,
      paymentDate: formatLocalIsoDate(paymentDate),
      notes: this.nullableTrimmed(this.form.controls.notes.value),
    });
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }
}
