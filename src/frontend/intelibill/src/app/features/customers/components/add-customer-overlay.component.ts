import { localizedErrorSignal } from '../../../core/i18n/localized-error-signal';
import {
  type OnInit,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Output,
  computed,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { type AbstractControl, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCheck } from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { PartyGstLookupService } from '../../../core/services/party-gst-lookup.service';
import { gstinStateCode, InputValidators } from '../../../shared/forms/input-validation';
import type { GstLookupResult, GstSetupChoice } from '../../../shared/gst/gst-registration-lookup.models';
import { GstRegistrationStartComponent } from '../../../shared/gst/gst-registration-start.component';
import { inactiveGstStatusLabel, partyGstPrefill } from '../../../shared/gst/party-gst-prefill';
import { GST_STATE_OPTIONS } from '../../../shared/gst/gst-state-codes';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import type { CustomerRegistrationType, CreditPolicyMode } from '../services/customer.service';
import { CUSTOMER_GST_REGISTRATION_TYPES, customerGstIdentifier } from '../utils/customer-gst-registration';
import { CustomersFacade } from '../state/customers.facade';
import {
  MAX_CREDIT_TERMS_DAYS,
  SELECTABLE_CREDIT_POLICIES,
  creditPolicyLabelKey,
  enforcedPolicyNeedsLimit,
} from '../utils/credit-policy.util';

@Component({
  selector: 'app-add-customer-overlay',
  standalone: true,
  imports: [
    GstRegistrationStartComponent,
    DefinitionAccessNoticeComponent,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucideCheck,
    ReactiveFormsModule,
    TranslocoPipe,
  ],
  templateUrl: './add-customer-overlay.component.html',
  styleUrl: './add-customer-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AddCustomerOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly partyGstLookup = inject(PartyGstLookupService);
  private readonly customersFacade = inject(CustomersFacade);
  private readonly authService = inject(AuthService);

  private readonly gstLookup = signal<GstLookupResult | null>(null);
  readonly editingDetails = signal(false);
  readonly lookupStartGstin = signal('');
  readonly lookupRegistration = (gstin: string) =>
    this.partyGstLookup.lookupRegistration(gstin, 'customer');

  readonly definitionAccess = inject(OperatingAccessHintService);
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

  private readonly activeRole = computed(() => {
    const session = this.authService.session();
    return session?.shops?.find((shop) => shop.shopId === session.activeShopId)?.role;
  });

  readonly form = this.formBuilder.nonNullable.group(
    {
      name: ['', InputValidators.requiredText(180)],
      phoneNumber: ['', InputValidators.phoneNumber()],
      address: ['', InputValidators.optionalText(320)],
      gstin: [''],
      registrationType: this.formBuilder.nonNullable.control<CustomerRegistrationType | ''>(''),
      stateCode: [''],
      alsoAddAsSupplier: [false],
      supplierCity: ['', InputValidators.optionalText(120)],
      supplierPin: ['', InputValidators.optionalText(16)],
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
        (form) => this.validateSupplierFields(form),
        InputValidators.gstinMatchesState('gstin', 'stateCode'),
        enforcedPolicyNeedsLimit('creditPolicyMode', 'creditLimit'),
      ],
    },
  );

  private readonly gstIdentifier = toSignal(this.form.controls.gstin.valueChanges, { initialValue: '' });
  private readonly registrationType = toSignal(this.form.controls.registrationType.valueChanges, { initialValue: '' });
  readonly hasGstIdentifier = computed(() => this.gstIdentifier().trim().length > 0);
  readonly usesUin = computed(() => this.registrationType() === 'Uin');
  readonly canAddSupplier = computed(() => this.activeRole() === 'Owner' && !this.usesUin());
  readonly alsoAddsSupplier = computed(() => this.canAddSupplier() && this.supplierSelected());
  readonly matchingLookup = computed(() => {
    const lookup = this.gstLookup();
    return !this.usesUin() && lookup?.gstin === this.gstIdentifier().trim().toUpperCase() ? lookup : null;
  });
  readonly inactiveLookupStatus = computed(() => inactiveGstStatusLabel(this.matchingLookup()));
  readonly gstLookupExpired = computed(() => this.serverError() === 'shops.createGst.expired');
  readonly lookupActionLabelKey = computed(() =>
    this.matchingLookup() ? 'shops.createGst.retry' : 'parties.createGst.find',
  );
  readonly submitDisabled = computed(() =>
    this.isSubmitting() || !!this.definitionAccess.blockingMessage() || this.gstLookupExpired(),
  );
  private readonly supplierSelected = toSignal(this.form.controls.alsoAddAsSupplier.valueChanges, { initialValue: false });

  readonly maxTermsDays = MAX_CREDIT_TERMS_DAYS;
  /** Credit limit, policy and terms are an owner's or manager's decision; the server refuses staff too. */
  readonly canEditCredit = computed(() => {
    const role = this.activeRole();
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

  startDetails(choice: GstSetupChoice): void {
    const lookup = choice.kind === 'lookup' ? choice.registration : null;
    const previous = this.gstLookup();
    this.gstLookup.set(lookup);
    if (choice.kind === 'unregistered') {
      this.form.patchValue({ gstin: '', registrationType: 'Unregistered' });
    } else if (lookup) {
      const { city, pin, name, address, gstin, stateCode, registrationType } = partyGstPrefill(lookup);
      if (lookup.gstin !== previous?.gstin) {
        this.form.patchValue({ name, address, gstin, stateCode, registrationType, supplierCity: city, supplierPin: pin });
      } else {
        this.form.patchValue({ gstin, stateCode });
      }
    }
    this.editingDetails.set(true);
  }

  retryGstLookup(): void {
    this.lookupStartGstin.set(this.form.controls.gstin.value.trim().toUpperCase());
    this.customersFacade.clearError();
    this.editingDetails.set(false);
  }

  keepManualDetails(): void {
    this.gstLookup.set(null);
    this.customersFacade.clearError();
  }

  ngOnInit(): void {
    if (!this.canEditCredit()) {
      this.form.controls.creditLimit.disable();
      this.form.controls.creditPolicyMode.disable();
      this.form.controls.creditTermsDays.disable();
    }
    this.customersFacade.clearError();
    this.customersFacade.clearMutationStatus();
  }

  onClose(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.closeRequested.emit();
  }

  onSubmit(): void {
    if (!this.editingDetails() || this.submitDisabled()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.customersFacade.clearError();
    this.customersFacade.clearMutationStatus();
    this.submitCustomer();
  }

  private submitCustomer(): void {
    const raw = this.form.getRawValue();
    const lookup = this.matchingLookup();
    this.customersFacade.addCustomer({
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
      ...this.supplierDetails(),
      ...(lookup ? { gstLookupId: lookup.lookupId } : {}),
    });
  }

  private supplierDetails() {
    const raw = this.form.getRawValue();
    return this.alsoAddsSupplier() ? {
      alsoAddAsSupplier: true,
      supplierCity: raw.supplierCity.trim(),
      supplierPin: raw.supplierPin.trim(),
    } : {};
  }

  private validateSupplierFields(form: AbstractControl) {
    if (form.get('alsoAddAsSupplier')?.value !== true
      || form.get('registrationType')?.value === 'Uin'
      || this.activeRole() !== 'Owner') {
      return null;
    }
    const getText = (name: string) => String(form.get(name)?.value ?? '').trim();
    const state = getText('stateCode') || gstinStateCode(getText('gstin'));
    const errors = {
      supplierAddressRequired: !getText('address'),
      supplierStateRequired: !state,
      supplierCityRequired: !getText('supplierCity'),
      supplierPinRequired: !getText('supplierPin'),
    };
    return Object.values(errors).some(Boolean) ? errors : null;
  }

  private nullableTrimmed(value: string | null): string | null {
    const normalized = (value ?? '').trim();
    return normalized.length > 0 ? normalized : null;
  }
}
