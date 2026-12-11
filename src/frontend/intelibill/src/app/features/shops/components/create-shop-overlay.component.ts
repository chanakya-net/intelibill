import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  EventEmitter,
  Injector,
  Input,
  Output,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { IbButtonDirective, IbDialogComponent, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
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
import { distinctUntilChanged, map, skip, startWith } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type { RootState } from '../../../core/state/app.state';
import { inactiveGstStatusLabel } from '../../../shared/gst/party-gst-prefill';
import {
  type ShopSetupAccess,
  setupLicenceError,
  shopSetupAccessFor,
  shopSetupStatusKey,
} from '../services/shop-setup-access';
import type { ShopGstLookupResult, ShopGstSetupChoice } from '../services/shop-gst-lookup.models';
import { type DeclarableTaxRegime, ShopService } from '../services/shop.service';
import { ShopsActions } from '../state/shops.actions';
import { selectShopsErrorMessage, selectShopsSubmitting } from '../state/shops.selectors';
import { createShopForm, createShopPayload, discardGstPrefill, isShopTaxComplete, prefillShopFromGst } from './create-shop-form';
import { CreateShopGstStartComponent } from './create-shop-gst-start.component';
import { CreateShopTaxFieldsComponent } from './create-shop-tax-fields.component';
import {
  applyTaxRegimeChoice,
  matchGstStateCode,
  toOptionalGstin,
} from './manage-shop/shop-tax-profile-form.helper';

export type CreateShopStep = 0 | 1 | 2;

@Component({
  selector: 'app-create-shop-overlay',
  standalone: true,
  imports: [
    CreateShopGstStartComponent,
    CreateShopTaxFieldsComponent,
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
  readonly lookupStartGstin = signal('');
  private readonly lookup = signal<ShopGstLookupResult | null>(null);
  readonly activeStep = signal<CreateShopStep>(0);
  readonly isSubmitting = this.store.selectSignal(selectShopsSubmitting);
  readonly serverError = this.store.selectSignal(selectShopsErrorMessage);

  @Input() firstShop = true;
  @Output() readonly closeRequested = new EventEmitter<void>();
  @Output() readonly billingRequested = new EventEmitter<void>();
  @Output() readonly accountSecurityRequested = new EventEmitter<void>();

  readonly licenceStatusKey = computed(() => (this.firstShop ? null : shopSetupStatusKey(this.sourceAccess())));
  readonly hasTopBanner = computed(() => Boolean(this.licenceStatusKey() || this.serverError()));

  readonly shopForm = createShopForm(this.formBuilder);
  private readonly gstNumber = toSignal(this.shopForm.controls.gstNumber.valueChanges, { initialValue: '' });
  readonly matchingLookup = computed(() => {
    const lookup = this.lookup();
    return lookup?.gstin === toOptionalGstin(this.gstNumber()) ? lookup : null;
  });
  readonly inactiveLookupStatus = computed(() => inactiveGstStatusLabel(this.matchingLookup()));
  readonly gstLookupExpired = computed(() => this.serverError() === 'shops.createGst.expired');

  constructor() {
    this.shopForm.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
    this.shopForm.controls.gstNumber.valueChanges.pipe(
      map(toOptionalGstin),
      startWith(null),
      distinctUntilChanged(),
      skip(1),
      takeUntilDestroyed(),
    ).subscribe(() => {
      if (this.lookup() && this.activeStep() === 2) {
        this.shopForm.controls.eInvoiceStatus.reset();
      }
    });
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
    return isShopTaxComplete(this.shopForm);
  }

  selectStep(step: CreateShopStep): void {
    if (this.isSubmitting() || this.activeStep() === 0) {
      return;
    }
    if (step === 0) {
      this.lookupStartGstin.set('');
    }
    if (step === 2) {
      this.syncStateToGstIfEmpty();
    }
    this.activeStep.set(step);
  }

  startBasics(choice: ShopGstSetupChoice): void {
    const previousLookup = this.lookup();
    const lookup = choice.kind === 'lookup' ? choice.registration : null;
    this.lookup.set(lookup);
    if (lookup) {
      prefillShopFromGst(this.shopForm, lookup, previousLookup?.gstin ?? null);
    } else {
      if (previousLookup) {
        discardGstPrefill(this.shopForm);
      }
      if (choice.kind === 'unregistered') {
        applyTaxRegimeChoice(this.shopForm, 'Unregistered');
      } else if (this.shopForm.controls.taxRegime.value === 'Unregistered') {
        this.shopForm.controls.taxRegime.reset();
      }
    }

    if (this.gstLookupExpired()) {
      this.store.dispatch(ShopsActions.clearError());
    }
    this.activeStep.set(1);
  }

  retryGstLookup(): void {
    this.lookupStartGstin.set(this.gstNumber());
    this.store.dispatch(ShopsActions.clearError());
    this.activeStep.set(0);
  }

  keepManualDetails(): void {
    this.lookup.set(null);
    this.store.dispatch(ShopsActions.clearError());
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

  ngOnInit(): void {
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.activeStep.set(0);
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
    if (this.isSubmitting() || !this.canCreate() || this.activeStep() === 0 || this.gstLookupExpired()) {
      return;
    }
    if (this.shopForm.invalid) {
      this.shopForm.markAllAsTouched();
      this.activeStep.set(this.isBasicsComplete() ? 2 : 1);
      return;
    }
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());

    const payload = createShopPayload(this.shopForm, this.matchingLookup());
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
}
