import { localizedErrorSignal } from '../../../core/i18n/localized-error-signal';
import {
  type OnInit,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Output,
  computed,
  inject,
  input,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheck } from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import { GST_STATE_OPTIONS } from '../../../shared/gst/gst-state-codes';
import type { CustomerRegistrationType, CreditPolicyMode, Customer } from '../services/customer.service';
import { CUSTOMER_GST_REGISTRATION_TYPES, customerGstIdentifier } from '../utils/customer-gst-registration';
import { CustomersFacade } from '../state/customers.facade';
import {
  MAX_CREDIT_TERMS_DAYS,
  SELECTABLE_CREDIT_POLICIES,
  creditPolicyLabelKey,
  enforcedPolicyNeedsLimit,
} from '../utils/credit-policy.util';

@Component({
  selector: 'app-edit-customer-overlay',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucideCheck,
    ReactiveFormsModule,
    TranslocoPipe,
  ],
  templateUrl: './edit-customer-overlay.component.html',
  styleUrl: './edit-customer-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EditCustomerOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly customersFacade = inject(CustomersFacade);
  private readonly authService = inject(AuthService);

  readonly customer = input.required<Customer>();
  readonly isSubmitting = this.customersFacade.submitting;
  readonly localizedError =
    localizedErrorSignal(this.customersFacade.localizedError);
  readonly serverError = this.customersFacade.errorMessage;

  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly registrationTypes = CUSTOMER_GST_REGISTRATION_TYPES;
  readonly stateOptions = [...GST_STATE_OPTIONS];
  readonly creditPolicyOptions = computed(() =>
    SELECTABLE_CREDIT_POLICIES.map((value) => ({
      value,
      label: creditPolicyLabelKey(value),
    })),
  );

  readonly form = this.formBuilder.nonNullable.group(
    {
      name: ['', InputValidators.requiredText(180)],
      phoneNumber: ['', InputValidators.phoneNumber()],
      address: ['', InputValidators.optionalText(320)],
      gstin: [''],
      registrationType: this.formBuilder.nonNullable.control<CustomerRegistrationType | ''>(''),
      stateCode: [''],
      isActive: [true],
      creditLimit: [
        0,
        [
          ...InputValidators.nonNegativeNumber(),
          Validators.max(99999999.99),
          InputValidators.maxFractionDigits(2),
        ],
      ],
      creditPolicyMode: ['NoCredit' as CreditPolicyMode, Validators.required],
      creditTermsDays: [
        null as number | null,
        [Validators.min(0), Validators.max(MAX_CREDIT_TERMS_DAYS)],
      ],
    },
    {
      validators: [
        customerGstIdentifier,
        InputValidators.gstinMatchesState('gstin', 'stateCode'),
        enforcedPolicyNeedsLimit('creditPolicyMode', 'creditLimit'),
      ],
    },
  );

  private readonly gstIdentifier = toSignal(this.form.controls.gstin.valueChanges, { initialValue: '' });
  private readonly registrationType = toSignal(this.form.controls.registrationType.valueChanges, { initialValue: '' });
  readonly hasGstIdentifier = computed(() => this.gstIdentifier().trim().length > 0);
  readonly usesUin = computed(() => this.registrationType() === 'Uin');

  readonly maxTermsDays = MAX_CREDIT_TERMS_DAYS;
  /** Credit limit, policy and terms are an owner's or manager's decision; the server refuses staff too. */
  readonly canEditCredit = computed(() => {
    const session = this.authService.session();
    const role = session?.shops?.find((shop) => shop.shopId === session.activeShopId)?.role;
    return role === 'Owner' || role === 'Manager';
  });
  private readonly selectedPolicy = toSignal(this.form.controls.creditPolicyMode.valueChanges, {
    initialValue: this.form.controls.creditPolicyMode.value,
  });
  /** Hint for the chosen policy, so a zero limit is never read as "unlimited". */
  readonly creditPolicyHintKey = computed(
    () => `customers.creditPolicy.hints.${this.selectedPolicy()}`,
  );

  fieldError(field: string) {
    return this.localizedError()?.fieldErrors.find((error) => error.field === field);
  }

  ngOnInit(): void {
    if (!this.canEditCredit()) {
      this.form.controls.creditLimit.disable();
      this.form.controls.creditPolicyMode.disable();
      this.form.controls.creditTermsDays.disable();
    }
    this.customersFacade.clearError();
    this.customersFacade.clearMutationStatus();

    const c = this.customer();
    this.form.patchValue({
      name: c.name,
      phoneNumber: c.phoneNumber,
      address: c.address ?? '',
      isActive: c.isActive,
      creditLimit: c.creditLimit,
      creditPolicyMode: c.creditPolicyMode,
      creditTermsDays: c.creditTermsDays ?? null,
      gstin: c.uin ?? c.gstin ?? '',
      registrationType: c.registrationType ?? '',
      stateCode: c.stateCode ?? '',
    });
  }

  onClose(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onSubmit(): void {
    if (this.isSubmitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.customersFacade.clearError();
    this.customersFacade.clearMutationStatus();
    const raw = this.form.getRawValue();
    this.customersFacade.editCustomer(this.customer().customerId, {
      name: raw.name.trim(),
      phoneNumber: raw.phoneNumber.trim(),
      address: this.nullableTrimmed(raw.address),
      isActive: raw.isActive,
      creditLimit: Number(raw.creditLimit ?? 0),
      creditPolicyMode: raw.creditPolicyMode,
      creditTermsDays: raw.creditTermsDays ?? null,
      gstin: this.usesUin() ? null : this.nullableTrimmed(raw.gstin)?.toUpperCase() ?? null,
      ...(this.usesUin() && raw.gstin.trim() ? { uin: raw.gstin.trim().toUpperCase() } : {}),
      ...(raw.registrationType && (raw.gstin.trim() || raw.registrationType === 'Unregistered')
        ? { registrationType: raw.registrationType }
        : {}),
      stateCode: raw.stateCode || null,
    });
  }

  private nullableTrimmed(value: string | null): string | null {
    const normalized = (value ?? '').trim();
    return normalized.length > 0 ? normalized : null;
  }
}
