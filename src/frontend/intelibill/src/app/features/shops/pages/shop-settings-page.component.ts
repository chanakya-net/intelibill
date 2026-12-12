import { NgTemplateOutlet } from '@angular/common';
import {
  type OnInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective, IbErrorBannerComponent, IbPageHeaderComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideExternalLink, LucidePlus, LucideRefreshCw } from '@lucide/angular';
import { Store } from '@ngrx/store';
import { BrnTabs, BrnTabsContent, BrnTabsList, BrnTabsTrigger } from '@spartan-ng/brain/tabs';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { NetworkStatusService } from '../../../core/services/network-status.service';
import type { RootState } from '../../../core/state/app.state';
import { BankAccountFormComponent } from '../../../shared/components/bank-account-form/bank-account-form.component';
import { ExpiryPolicyFormComponent } from '../../expiry/components/expiry-policy-form.component';
import {
  SHOP_SETTINGS_TABS,
  type ShopSettingsTab,
  createManageBankForm,
  createManageShopForm,
  mapManageBankFormToUpdateBankDetailsRequest,
  mapSetupProfileRequest,
  parseShopSettingsTab,
  patchManageBankFormFromDetails,
  patchManageShopFormFromDetails,
} from '../components/manage-shop/manage-shop-form.helper';
import { ShopPurchaseBasisComponent } from '../components/manage-shop/shop-purchase-basis.component';
import { ShopBasicInfoFormComponent } from '../components/manage-shop/shop-basic-info-form.component';
import { ShopGstFilingProfileComponent } from '../components/manage-shop/shop-gst-filing-profile.component';
import { ShopLogoUploadComponent } from '../components/manage-shop/shop-logo-upload.component';
import { ShopMembersTableComponent } from '../components/manage-shop/shop-members-table.component';
import { ShopOfflineDeviceSettingsComponent } from '../components/manage-shop/shop-offline-device-settings.component';
import { ShopOfflineCutoverPanelComponent } from '../components/manage-shop/shop-offline-cutover-panel.component';
import { ShopTaxProfileFormComponent } from '../components/manage-shop/shop-tax-profile-form.component';
import { ShopTallySettingsComponent } from '../components/manage-shop/shop-tally-settings.component';
import { ShopTillSettingsComponent } from '../components/manage-shop/shop-till-settings.component';
import { ShopOverlayTriggersService } from '../services/shop-overlay-triggers.service';
import { type ShopLicenceRefusal, shopSetupAccessFor, shopSetupStatusKey } from '../services/shop-setup-access';
import type { UpdateShopRequest, UpdateShopTaxProfileRequest } from '../services/shop.service';
import { ShopsActions } from '../state/shops.actions';
import {
  selectSelectedShopDetails,
  selectShops,
  selectShopsErrorMessage,
  selectShopsLastMutationSucceeded,
  selectShopsLastMutationType,
  selectShopsLoadingDetails,
  selectShopsSubmitting,
} from '../state/shops.selectors';

@Component({
  selector: 'app-shop-settings-page',
  standalone: true,
  imports: [
    BrnTabs,
    BrnTabsContent,
    BrnTabsList,
    BrnTabsTrigger,
    NgTemplateOutlet,
    ReactiveFormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    BankAccountFormComponent,
    ExpiryPolicyFormComponent,
    ShopPurchaseBasisComponent,
    ShopBasicInfoFormComponent,
    ShopGstFilingProfileComponent,
    ShopLogoUploadComponent,
    ShopMembersTableComponent,
    ShopOfflineDeviceSettingsComponent,
    ShopOfflineCutoverPanelComponent,
    ShopTaxProfileFormComponent,
    ShopTallySettingsComponent,
    ShopTillSettingsComponent,
    LucideExternalLink,
    LucidePlus,
    LucideRefreshCw,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-settings-page.component.html',
  styleUrl: './shop-settings-page.component.scss',
})
export class ShopSettingsPageComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly authService = inject(AuthService);
  private readonly shopContext = inject(ShopContextService);
  private readonly networkStatus = inject(NetworkStatusService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly overlayTriggers = inject(ShopOverlayTriggersService);
  private readonly cdr = inject(ChangeDetectorRef);

  private readonly storedShops = this.store.selectSignal(selectShops);
  readonly shops = computed(() =>
    this.storedShops().length > 0 ? this.storedShops() : (this.authService.session()?.shops ?? []),
  );
  readonly isSubmitting = this.store.selectSignal(selectShopsSubmitting);
  readonly isLoadingDetails = this.store.selectSignal(selectShopsLoadingDetails);
  readonly serverError = this.store.selectSignal(selectShopsErrorMessage);
  readonly selectedShopDetails = this.store.selectSignal(selectSelectedShopDetails);
  readonly lastMutationType = this.store.selectSignal(selectShopsLastMutationType);
  readonly lastMutationSucceeded = this.store.selectSignal(selectShopsLastMutationSucceeded);

  readonly tabs = SHOP_SETTINGS_TABS;
  readonly activeTab = signal<ShopSettingsTab>('general');
  readonly selectedShopId = signal('');
  readonly activePurchaseSettings = computed(() => this.shopContext.scope()?.shopId === this.selectedShopId());
  readonly regularShop = computed(() => this.details()?.taxProfile?.taxRegime === 'Regular');
  readonly selectedShopRole = computed(() => this.shops().find((s) => s.shopId === this.selectedShopId())?.role ?? '');
  readonly details = computed(() => {
    const d = this.selectedShopDetails();
    return d?.shopId === this.selectedShopId() ? d : null;
  });
  readonly setupAccess = computed(() => shopSetupAccessFor(this.selectedShopId(), this.details()?.setupAccess));
  readonly licenceStatusKey = computed(() => shopSetupStatusKey(this.setupAccess()));
  readonly isSelectedShopOwner = computed(() => this.selectedShopRole().toLowerCase() === 'owner');
  readonly isSelectedShopOwnerOrManager = computed(() => ['owner', 'manager'].includes(this.selectedShopRole().toLowerCase()));
  readonly canEditProfile = computed(() => this.isSelectedShopOwner() && !!this.setupAccess()?.writableProfileFields.length);
  readonly canEditTax = computed(() => this.isSelectedShopOwner() && this.setupAccess()?.canPrepareTax === true);
  readonly showTaxProfile = computed(
    () => !!this.details() && (!this.isSelectedShopOwner() || this.setupAccess()?.canPrepareTax !== false),
  );
  readonly canEditOperating = computed(() => this.isSelectedShopOwner() && this.setupAccess()?.canEditOperatingSettings === true);

  readonly isUpdatePending = signal(false);
  readonly isBankDetailsPending = signal(false);
  readonly isTaxProfilePending = signal(false);
  readonly taxProfileError = computed(() => (this.lastMutationType() === 'update-tax-profile' ? this.serverError() : ''));
  readonly taxProfileSaved = computed(() => this.lastMutationType() === 'update-tax-profile' && this.lastMutationSucceeded());
  readonly profileSaved = computed(() => this.lastMutationType() === 'update' && this.lastMutationSucceeded());
  readonly bankSaved = computed(() => this.lastMutationType() === 'update-bank-details' && this.lastMutationSucceeded());
  readonly profileError = computed(() => (this.lastMutationType() === 'update' || !this.setupAccess() ? this.serverError() : ''));
  readonly bankError = computed(() => (this.lastMutationType() === 'update-bank-details' ? this.serverError() : ''));

  readonly form = createManageShopForm(this.formBuilder);
  readonly bankForm = createManageBankForm(this.formBuilder);
  private hasUnsavedBasicInfo = false;

  constructor() {
    this.form.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
    this.bankForm.events.pipe(takeUntilDestroyed()).subscribe(() => this.cdr.markForCheck());
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const parsed = parseShopSettingsTab(params.get('tab'));
      if (parsed) {
        this.activeTab.set(parsed);
      }
    });
    this.registerEffects();
  }

  ngOnInit(): void {
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    const available = this.shops();
    if (!available.length) {
      return;
    }
    const preferredId = this.shopContext.scope()?.shopId ?? this.authService.session()?.activeShopId ?? '';
    const initialShopId = available.find((s) => s.shopId === preferredId)?.shopId ?? available[0].shopId;
    this.loadShop(initialShopId);
  }

  roleLabelKey(role: string): string {
    const normalized = role.toLowerCase();
    return ['owner', 'manager', 'staff'].includes(normalized) ? `users.${normalized}` : 'shops.unknown';
  }

  onTabActivated(tab: string): void {
    const parsed = parseShopSettingsTab(tab);
    if (!parsed || parsed === this.activeTab()) {
      return;
    }
    this.activeTab.set(parsed);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { tab: parsed },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  onAddShopRequested(): void {
    this.overlayTriggers.requestCreateShop();
  }

  onShopSelectionChange(): void {
    const shopId = this.form.controls.shopId.value;
    if (!shopId || shopId === this.selectedShopId()) {
      return;
    }
    if (this.isSubmitting() || this.isLoadingDetails()) {
      this.form.controls.shopId.setValue(this.selectedShopId());
      return;
    }
    this.loadShop(shopId);
  }

  onBasicInfoFormChange(payload: Partial<UpdateShopRequest>): void {
    this.hasUnsavedBasicInfo = true;
    this.form.patchValue({
      name: payload.name ?? '',
      address: payload.address ?? '',
      city: payload.city ?? '',
      state: payload.state ?? '',
      pincode: payload.pincode ?? '',
      contactPerson: payload.contactPerson ?? '',
      mobileNumber: payload.mobileNumber ?? '',
      gstNumber: payload.gstNumber ?? '',
    });
  }

  refreshAccess(): void {
    const shopId = this.selectedShopId();
    if (shopId && !this.isSubmitting() && !this.isLoadingDetails()) {
      this.store.dispatch(ShopsActions.loadShopDetailsRequested({ shopId }));
    }
  }

  onSubmitProfile(): void {
    if (this.isSubmitting() || this.isLoadingDetails()) {
      return;
    }
    if (!this.isSelectedShopOwner()) {
      this.store.dispatch(ShopsActions.updateShopFailed({ errorMessage: 'errors.shops.onlyOwnersCanUpdate' }));
      return;
    }
    const details = this.details();
    const access = this.setupAccess();
    if (!details || !access || !this.canEditProfile()) {
      return;
    }
    const invalid = access.writableProfileFields.some((f) => f !== 'gstNumber' && this.form.controls[f].invalid);
    if (invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.isUpdatePending.set(true);
    const payload = mapSetupProfileRequest(this.form, details, access.writableProfileFields);
    this.store.dispatch(ShopsActions.updateShopRequested({ shopId: details.shopId, payload }));
  }

  onSaveTaxProfile(payload: UpdateShopTaxProfileRequest): void {
    if (this.isSubmitting() || this.isLoadingDetails()) {
      return;
    }
    if (!this.isSelectedShopOwner()) {
      this.store.dispatch(ShopsActions.updateShopTaxProfileFailed({ errorMessage: 'errors.shops.onlyOwnersCanUpdate' }));
      return;
    }
    if (!this.canEditTax()) {
      return;
    }
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.isTaxProfilePending.set(true);
    this.store.dispatch(ShopsActions.updateShopTaxProfileRequested({ shopId: this.selectedShopId(), payload }));
  }

  onSaveBankDetails(): void {
    if (this.isSubmitting() || this.isLoadingDetails() || !this.canEditOperating()) {
      return;
    }
    if (this.bankForm.invalid) {
      this.bankForm.markAllAsTouched();
      return;
    }
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.isBankDetailsPending.set(true);
    const payload = mapManageBankFormToUpdateBankDetailsRequest(this.bankForm);
    this.store.dispatch(ShopsActions.updateShopBankDetailsRequested({ shopId: this.selectedShopId(), payload }));
  }

  onOperatingSettingsRefused(refusal: ShopLicenceRefusal): void {
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.store.dispatch(ShopsActions.shopLicenceRefused({ ...refusal }));
  }

  private loadShop(shopId: string): void {
    this.form.controls.shopId.setValue(shopId);
    this.selectedShopId.set(shopId);
    this.isUpdatePending.set(false);
    this.isBankDetailsPending.set(false);
    this.isTaxProfilePending.set(false);
    this.hasUnsavedBasicInfo = false;
    this.bankForm.markAsPristine();
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.store.dispatch(ShopsActions.selectShop({ shopId }));
    this.store.dispatch(ShopsActions.loadShopDetailsRequested({ shopId }));
    void this.networkStatus.checkConnectivity();
  }

  private registerEffects(): void {
    effect(() => {
      const details = this.details();
      if (!details) {
        if (!this.isLoadingDetails()) {
          this.hasUnsavedBasicInfo = false;
          this.form.reset({ shopId: this.selectedShopId() });
          this.bankForm.reset();
        }
        return;
      }
      if (!this.hasUnsavedBasicInfo) {
        patchManageShopFormFromDetails(this.form, details);
      }
      if (this.bankForm.pristine) {
        patchManageBankFormFromDetails(this.bankForm, details);
      }
    });

    effect(() => {
      if (this.isSubmitting()) {
        return;
      }
      const mutation = this.lastMutationType();
      if (this.isUpdatePending() && mutation === 'update') {
        this.isUpdatePending.set(false);
        if (this.lastMutationSucceeded()) {
          this.hasUnsavedBasicInfo = false;
        }
      }
      if (this.isBankDetailsPending() && mutation === 'update-bank-details') {
        this.isBankDetailsPending.set(false);
        if (this.lastMutationSucceeded()) {
          this.bankForm.markAsPristine();
        }
      }
      if (this.isTaxProfilePending() && mutation === 'update-tax-profile') {
        this.isTaxProfilePending.set(false);
      }
    });
  }
}
