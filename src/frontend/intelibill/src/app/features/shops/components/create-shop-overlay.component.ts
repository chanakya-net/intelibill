import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  Injector,
  Input,
  OnInit,
  Output,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowLeft,
  LucideArrowRight,
  LucideCheck,
  LucideCreditCard,
  LucideFileText,
  LucideRefreshCw,
  LucideShield,
  LucideStore,
} from '@lucide/angular';
import { Store } from '@ngrx/store';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { RootState } from '../../../core/state/app.state';
import { InputValidators } from '../../../shared/forms/input-validation';
import { GST_STATE_OPTIONS } from '../../../shared/gst/gst-state-codes';
import {
  type ShopSetupAccess,
  setupLicenceError,
  shopSetupAccessFor,
  shopSetupStatusKey,
} from '../services/shop-setup-access';
import { CreateShopRequest, DeclarableTaxRegime, ShopService } from '../services/shop.service';
import { ShopsActions } from '../state/shops.actions';
import { selectShopsErrorMessage, selectShopsSubmitting } from '../state/shops.selectors';
import {
  E_INVOICE_STATUS_OPTIONS,
  TAX_REGIME_OPTIONS,
  applyTaxRegimeChoice,
  createTaxProfileControls,
  isInvoiceSeriesExpanded,
  matchGstStateCode,
  shouldShowGstinField,
  taxRegistrationValidator,
  toCreateShopTaxProfileRequest,
  toOptionalGstin,
  translatedOptions,
} from './manage-shop/shop-tax-profile-form.helper';

export type CreateShopStep = 1 | 2;

@Component({
  selector: 'app-create-shop-overlay',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    TranslocoPipe,
    IbButtonDirective,
    IbDialogComponent,
    IbErrorBannerComponent,
    LucideArrowLeft,
    LucideArrowRight,
    LucideCheck,
    LucideCreditCard,
    LucideFileText,
    LucideRefreshCw,
    LucideShield,
    LucideStore,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './create-shop-overlay.component.html',
  styleUrl: './create-shop-overlay.component.scss',
})
export class CreateShopOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly sourceAccess = signal<ShopSetupAccess | null>(null);
  readonly checkingAccess = signal(false);
  readonly activeStep = signal<CreateShopStep>(1);
  readonly isSubmitting = this.store.selectSignal(selectShopsSubmitting);
  readonly serverError = this.store.selectSignal(selectShopsErrorMessage);

  @Input() firstShop = true;
  @Output() readonly closeRequested = new EventEmitter<void>();
  @Output() readonly billingRequested = new EventEmitter<void>();
  @Output() readonly accountSecurityRequested = new EventEmitter<void>();

  readonly stateOptions = [...GST_STATE_OPTIONS];
  readonly regimeOptions = translatedOptions(inject(TranslocoService), TAX_REGIME_OPTIONS);
  readonly eInvoiceOptions = translatedOptions(inject(TranslocoService), E_INVOICE_STATUS_OPTIONS);
  readonly licenceStatusKey = computed(() => (this.firstShop ? null : shopSetupStatusKey(this.sourceAccess())));

  // The GST registration is declared with the shop: a shop cannot bill until it has one.
  readonly shopForm = this.formBuilder.nonNullable.group(
    {
      name: ['', InputValidators.requiredText(120)],
      address: ['', InputValidators.requiredText(320)],
      city: ['', InputValidators.requiredText(120)],
      state: ['', InputValidators.requiredText(120)],
      pincode: ['', InputValidators.requiredText(16)],
      contactPerson: ['', InputValidators.optionalText(120)],
      mobileNumber: ['', InputValidators.optionalText(32)],
      gstNumber: ['', InputValidators.gstin()],
      ...createTaxProfileControls(),
    },
    { validators: taxRegistrationValidator() },
  );

  constructor() {
    this.shopForm.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
    effect(() => {
      const message = this.serverError();
      if (typeof message === 'string' && message.startsWith('billing.status.') && !message.endsWith('.busy')) {
        this.sourceAccess.set(null);
      }
    });
  }

  canCreate(): boolean {
    if (this.firstShop) {
      return true;
    }
    const scope = this.injector.get(ShopContextService).scope();
    return this.sourceAccess()?.shopId === scope?.shopId && this.sourceAccess()?.canCreateAdditionalShop === true;
  }

  isBasicsComplete(): boolean {
    const c = this.shopForm.controls;
    return c.name.valid && c.address.valid && c.city.valid && c.state.valid && c.pincode.valid;
  }

  isTaxComplete(): boolean {
    const c = this.shopForm.controls;
    return (
      c.stateCode.valid &&
      c.taxRegime.valid &&
      c.gstNumber.valid &&
      c.legalName.valid &&
      c.invoiceSeriesCode.valid &&
      c.creditNoteSeriesCode.valid &&
      !this.shopForm.errors
    );
  }

  selectStep(step: CreateShopStep): void {
    if (this.isSubmitting()) {
      return;
    }
    if (step === 2) {
      this.syncStateToGstIfEmpty();
    }
    this.activeStep.set(step);
  }

  continueToTax(): void {
    if (!this.isBasicsComplete()) {
      const c = this.shopForm.controls;
      for (const control of [c.name, c.address, c.city, c.state, c.pincode]) {
        control.markAsTouched();
      }
      return;
    }
    this.syncStateToGstIfEmpty();
    this.activeStep.set(2);
  }

  selectRegime(regime: DeclarableTaxRegime): void {
    if (!this.canCreate() || this.isSubmitting()) {
      return;
    }
    applyTaxRegimeChoice(this.shopForm, regime);
  }

  isRegularRegime(): boolean {
    return this.shopForm.controls.taxRegime.value === 'Regular';
  }

  isUnregisteredRegime(): boolean {
    return this.shopForm.controls.taxRegime.value === 'Unregistered';
  }

  showGstinField(): boolean {
    return shouldShowGstinField(this.shopForm);
  }

  isSeriesExpanded(): boolean {
    return isInvoiceSeriesExpanded(
      this.shopForm.controls.invoiceSeriesCode,
      this.shopForm.controls.creditNoteSeriesCode,
    );
  }

  ngOnInit(): void {
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    if (!this.firstShop) {
      this.refreshAccess();
    }
  }

  refreshAccess(): void {
    if (this.firstShop || this.checkingAccess()) {
      return;
    }
    const context = this.injector.get(ShopContextService);
    const scope = context.scope();
    const shopId = scope?.shopId;
    if (!shopId || this.injector.get(AuthService).session()?.activeShopId !== shopId) {
      return;
    }
    this.checkingAccess.set(true);
    this.sourceAccess.set(null);
    this.store.dispatch(ShopsActions.clearError());
    this.injector
      .get(ShopService)
      .getShopDetails(shopId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (details) => {
          this.checkingAccess.set(false);
          if (scope === context.scope() && details.shopId === shopId) {
            this.sourceAccess.set(shopSetupAccessFor(shopId, details.setupAccess));
          }
        },
        error: (error: { error?: unknown }) => {
          this.checkingAccess.set(false);
          const message = setupLicenceError(error.error);
          if (scope === context.scope() && message) {
            this.store.dispatch(ShopsActions.createShopFailed({ errorMessage: message }));
          }
        },
      });
  }

  onClose(): void {
    if (!this.isSubmitting()) {
      this.closeRequested.emit();
    }
  }

  submit(): void {
    if (this.isSubmitting() || !this.canCreate()) {
      return;
    }
    if (this.shopForm.invalid) {
      this.shopForm.markAllAsTouched();
      this.activeStep.set(this.isBasicsComplete() ? 2 : 1);
      return;
    }
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());

    const values = this.shopForm.getRawValue();
    const payload: CreateShopRequest = {
      name: values.name.trim(),
      address: values.address.trim(),
      city: values.city.trim(),
      state: values.state.trim(),
      pincode: values.pincode.trim(),
      contactPerson: this.toOptionalValue(values.contactPerson),
      mobileNumber: this.toOptionalValue(values.mobileNumber),
      gstNumber: toOptionalGstin(values.gstNumber) ?? undefined,
      taxProfile: toCreateShopTaxProfileRequest(values),
    };
    this.store.dispatch(ShopsActions.createShopRequested({ payload }));
  }

  private syncStateToGstIfEmpty(): void {
    if (this.shopForm.controls.stateCode.value) {
      return;
    }
    const matched = matchGstStateCode(this.shopForm.controls.state.value);
    if (matched) {
      this.shopForm.controls.stateCode.setValue(matched, { emitEvent: false });
    }
  }

  private toOptionalValue(value: string): string | undefined {
    const normalized = value.trim();
    return normalized.length > 0 ? normalized : undefined;
  }
}
