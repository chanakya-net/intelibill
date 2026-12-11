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
  linkedSignal,
  signal,
  untracked,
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

/** What the typed allocation amounts were entered against. */
interface AllocationScope {
  readonly supplier: string;
  readonly paymentDate: string;
  readonly refresh: number;
  readonly submitting: boolean;
  readonly failed: boolean;
}

/**
 * Typed amounts belong to one balances request. A new supplier, payment date or explicit refresh loads new
 * targets, and a finished submit without an error has settled them, so both start from blank. A submit that
 * failed keeps the amounts so the merchant can correct and retry.
 */
function keepsAllocations(previous: AllocationScope, next: AllocationScope): boolean {
  const sameRequest = previous.supplier === next.supplier
    && previous.paymentDate === next.paymentDate
    && previous.refresh === next.refresh;
  const settled = previous.submitting && !next.submitting && !next.failed;
  return sameRequest && !settled;
}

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
  private readonly paymentDateIso = computed(() => {
    const date = this.paymentDate();
    return date ? formatLocalIsoDate(date) : '';
  });

  readonly settlementPreview = inject(PaymentSettlementPreviewService).watch(
    'Supplier',
    this.targetId,
    this.paymentDateIso,
    computed(() => ({
      refresh: this.refresh(),
      submitting: this.submitting(),
      error: this.serverError(),
    })),
  );
  private readonly allocationScope = computed<AllocationScope>(() => ({
    supplier: this.targetId(),
    paymentDate: this.paymentDateIso(),
    refresh: this.refresh(),
    submitting: this.submitting(),
    failed: !!this.serverError(),
  }));
  /** Raw text typed per target, so a re-rendered input shows exactly what will be submitted. */
  private readonly entered = linkedSignal<AllocationScope, Readonly<Record<string, string>>>({
    source: this.allocationScope,
    computation: (scope, previous) => (previous && keepsAllocations(previous.source, scope) ? previous.value : {}),
  });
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
  /**
   * Values written into the allocation inputs. It reads the typed text untracked, so it changes only when the
   * inputs are rebuilt (new targets) or the amounts are reset, never while the merchant types: writing back a
   * number input's value mid-edit (for example "1.") would clear it.
   */
  readonly allocationInputValues = computed(() => {
    const targets = this.targets();
    const entered = untracked(this.entered);
    return Object.fromEntries(targets.map(target => [target.id, entered[target.id] ?? '']));
  });
  private readonly amounts = computed(() => {
    const entered = this.entered();
    return Object.fromEntries(this.targets().map(target => [target.id, Number(entered[target.id] ?? '')]));
  });
  readonly allocations = computed(() => this.targets().flatMap(target => {
    const amount = this.amounts()[target.id];
    return amount > 0 ? [{ targetId: target.id, targetType: target.type, amount }] : [];
  }));
  readonly allocationsValid = computed(() => {
    const values = this.amounts();
    const cents = (amount: number) => Math.round(amount * 100);
    return this.targets().every(target => {
      const value = values[target.id];
      return Number.isFinite(value) && value >= 0 && value === cents(value) / 100 && value <= target.open;
    }) && this.allocations().reduce((sum, value) => sum + cents(value.amount), 0) <= cents(this.amount() ?? 0);
  });

  setAllocation(id: string, value: string): void {
    this.entered.update(previous => ({ ...previous, [id]: value }));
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
        // eslint-disable-next-line @typescript-eslint/no-non-null-assertion -- The required amount control passed form validation above.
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
      // eslint-disable-next-line @typescript-eslint/no-non-null-assertion -- The required amount control passed form validation above.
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
