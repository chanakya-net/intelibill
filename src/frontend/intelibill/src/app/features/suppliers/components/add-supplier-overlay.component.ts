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
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';

import { PartyGstLookupService } from '../../../core/services/party-gst-lookup.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import type { GstLookupResult, GstSetupChoice } from '../../../shared/gst/gst-registration-lookup.models';
import { GstRegistrationStartComponent } from '../../../shared/gst/gst-registration-start.component';
import { inactiveGstStatusLabel, partyGstPrefill } from '../../../shared/gst/party-gst-prefill';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import { SupplierGstFieldsComponent } from './supplier-gst-fields.component';
import { createSupplierGstForm, supplierGstRequest, supplierNeedsGstin } from './supplier-gst-form';
import { SuppliersFacade } from '../state/suppliers.facade';

@Component({
  selector: 'app-add-supplier-overlay',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    GstRegistrationStartComponent,
    ReactiveFormsModule,
    TranslocoPipe,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    DefinitionAccessNoticeComponent,
    SupplierGstFieldsComponent,
  ],
  templateUrl: './add-supplier-overlay.component.html',
  styleUrl: './supplier-form-dialog.scss',
})
export class AddSupplierOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly partyGstLookup = inject(PartyGstLookupService);
  private readonly suppliersFacade = inject(SuppliersFacade);

  private readonly gstLookup = signal<GstLookupResult | null>(null);
  readonly editingDetails = signal(false);
  readonly lookupStartGstin = signal('');
  readonly lookupRegistration = (gstin: string) =>
    this.partyGstLookup.lookupRegistration(gstin, 'supplier');

  readonly definitionAccess = inject(OperatingAccessHintService);
  readonly isSubmitting = this.suppliersFacade.isSubmitting;
  readonly serverError = this.suppliersFacade.errorMessage;

  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly form = this.formBuilder.nonNullable.group({
    name: ['', InputValidators.requiredText(180)],
    contactPersonName: ['', InputValidators.optionalText(120)],
    contactPersonPhone: ['', InputValidators.phoneNumber({ required: false, maxLength: 32 })],
    address: ['', InputValidators.requiredText(320)],
    city: ['', InputValidators.requiredText(120)],
    gst: createSupplierGstForm(),
    pin: ['', InputValidators.requiredText(16)],
    isActive: [true],
    isPreferred: [false],
    alsoAddAsCustomer: [false],
  }, {
    validators: (form) => {
      const selected = form.get('alsoAddAsCustomer')?.value === true;
      const overseas = form.get(['gst', 'registrationType'])?.value === 'Overseas';
      const missingPhone = !String(form.get('contactPersonPhone')?.value ?? '').trim();
      return selected && !overseas && missingPhone ? { customerPhoneRequired: true } : null;
    },
  });

  private readonly gstin = toSignal(this.form.controls.gst.controls.gstin.valueChanges, { initialValue: '' });
  private readonly registrationType = toSignal(this.form.controls.gst.controls.registrationType.valueChanges, {
    initialValue: this.form.controls.gst.controls.registrationType.value,
  });
  readonly canAddCustomer = computed(() => this.registrationType() !== 'Overseas');
  readonly alsoAddsCustomer = computed(() => this.canAddCustomer() && this.customerSelected());
  readonly matchingLookup = computed(() => {
    const lookup = this.gstLookup();
    const registered = supplierNeedsGstin(this.registrationType());
    return registered && lookup?.gstin === this.gstin().trim().toUpperCase() ? lookup : null;
  });
  readonly inactiveLookupStatus = computed(() => inactiveGstStatusLabel(this.matchingLookup()));
  readonly gstLookupExpired = computed(() => this.serverError() === 'shops.createGst.expired');
  readonly lookupActionLabelKey = computed(() =>
    this.matchingLookup() ? 'shops.createGst.retry' : 'parties.createGst.find',
  );
  readonly submitDisabled = computed(() =>
    this.isSubmitting() || !!this.definitionAccess.blockingMessage() || this.gstLookupExpired(),
  );
  private readonly customerSelected = toSignal(this.form.controls.alsoAddAsCustomer.valueChanges, { initialValue: false });

  startDetails(choice: GstSetupChoice): void {
    const lookup = choice.kind === 'lookup' ? choice.registration : null;
    const previous = this.gstLookup();
    this.gstLookup.set(lookup);
    if (choice.kind === 'unregistered') {
      this.form.controls.gst.patchValue({ gstin: '', registrationType: 'Unregistered', pan: '', legalName: '' });
    } else if (lookup) {
      const { name, address, city, pin, registrationType, gstin, stateCode, legalName } = partyGstPrefill(lookup);
      if (lookup.gstin !== previous?.gstin) {
        this.form.patchValue({
          name, address, city, pin,
          gst: { registrationType, gstin, stateCode, legalName, pan: gstin.slice(2, 12) },
        });
      } else {
        this.form.controls.gst.patchValue({ gstin, stateCode, pan: gstin.slice(2, 12) });
      }
    }
    this.editingDetails.set(true);
  }

  retryGstLookup(): void {
    this.lookupStartGstin.set(this.gstin().trim().toUpperCase());
    this.suppliersFacade.clearError();
    this.editingDetails.set(false);
  }

  keepManualDetails(): void {
    this.gstLookup.set(null);
    this.suppliersFacade.clearError();
  }

  ngOnInit(): void {
    this.suppliersFacade.clearError();
    this.suppliersFacade.clearMutationStatus();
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
    this.suppliersFacade.clearError();
    this.suppliersFacade.clearMutationStatus();
    const lookup = this.matchingLookup();
    this.suppliersFacade.addSupplier({
      name: this.form.controls.name.value.trim(),
      contactPersonName: this.nullableTrimmed(this.form.controls.contactPersonName.value),
      contactPersonPhone: this.nullableTrimmed(this.form.controls.contactPersonPhone.value),
      address: this.form.controls.address.value.trim(),
      city: this.form.controls.city.value.trim(),
      ...supplierGstRequest(this.form.controls.gst),
      pin: this.form.controls.pin.value.trim(),
      isActive: this.form.controls.isActive.value,
      isPreferred: this.form.controls.isPreferred.value,
      ...(this.alsoAddsCustomer() ? { alsoAddAsCustomer: true } : {}),
      ...(lookup ? { gstLookupId: lookup.lookupId } : {}),
    });
  }

  private nullableTrimmed(value: string): string | null {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : null;
  }
}
