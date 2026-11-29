import { ExpiryPolicyFormComponent } from '../../expiry/components/expiry-policy-form.component';
import { CommonModule } from '@angular/common';
import { Component, ElementRef, EventEmitter, Input, OnInit, Output, afterRenderEffect, computed, effect, inject, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormsModule, ReactiveFormsModule, FormBuilder } from '@angular/forms';
import { Store } from '@ngrx/store';
import { TranslocoPipe } from '@jsverse/transloco';

import { ButtonModule } from 'primeng/button';
import { ProgressSpinnerModule } from 'primeng/progressspinner';
import { StepperModule } from 'primeng/stepper';

import { UserShop } from '../../../core/auth/auth.models';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { NetworkStatusService } from '../../../core/services/network-status.service';
import { RootState } from '../../../core/state/app.state';
import { OfflineSalesDeviceSettings, OfflineSalesDeviceSettingsStorage } from '../../../core/storage/offline-sales-device-settings.storage';
import { BankAccountFormComponent } from '../../../shared/components/bank-account-form/bank-account-form.component';
import { OfflineSalesDeviceEnablementService } from '../../sales/services/offline-sales-device-enablement.service';
import { OfflinePackService } from '../../../core/service-worker/offline-pack.service';
import { LocaleFormattingService } from '../../../core/i18n/locale-formatting.service';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { UpdateShopRequest, UpdateShopTaxProfileRequest } from '../services/shop.service';
import { shopSetupAccessFor, shopSetupStatusKey, type ShopLicenceRefusal } from '../services/shop-setup-access';
import { ShopsActions } from '../state/shops.actions';
import {
  selectSelectedShopDetails,
  selectShopsErrorMessage,
  selectShopsLastMutationSucceeded,
  selectShopsLastMutationType,
  selectShopsLoadingDetails,
  selectShopsSubmitting,
} from '../state/shops.selectors';
import { createManageBankForm, createManageShopForm, mapManageBankFormToUpdateBankDetailsRequest, mapSetupProfileRequest, patchManageBankFormFromDetails, patchManageShopFormFromDetails } from './manage-shop/manage-shop-form.helper';
import { formatOfflinePackVersion, formatOfflineSnapshotAgeLabel, getOfflineInvoiceRemainingCount, getOfflinePermitDisplayState, getOfflineReadinessState, offlineEnablementErrorKeyForReason, offlineEnablementProgressKey } from './manage-shop/manage-shop-offline.helper';
import { ShopBasicInfoFormComponent } from './manage-shop/shop-basic-info-form.component';
import { ShopLogoUploadComponent } from './manage-shop/shop-logo-upload.component';
import { ShopMembersTableComponent } from './manage-shop/shop-members-table.component';
import { ShopTaxProfileFormComponent } from './manage-shop/shop-tax-profile-form.component';
import { ShopTillSettingsComponent } from './manage-shop/shop-till-settings.component';

@Component({
  selector: 'app-manage-shop-overlay',
  standalone: true,
  imports: [
    CommonModule,
    ExpiryPolicyFormComponent,
    FormsModule,
    ReactiveFormsModule,
    ButtonModule,
    ProgressSpinnerModule,
    StepperModule,
    TranslocoPipe,
    RouterLink,
    LocaleInstantPipe,
    BankAccountFormComponent,
    ShopBasicInfoFormComponent,
    ShopLogoUploadComponent,
    ShopMembersTableComponent,
    ShopTaxProfileFormComponent,
    ShopTillSettingsComponent,
  ],
  host: { '(window:storage)': 'onOfflineStorageChange($event)' },
  templateUrl: './manage-shop-overlay.component.html',
  styleUrl: './manage-shop-overlay.component.scss',
})
export class ManageShopOverlayComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly store = inject(Store<RootState>);
  private readonly shopContext = inject(ShopContextService);
  readonly networkStatus = inject(NetworkStatusService);
  private readonly offlineDeviceSettingsStorage = inject(OfflineSalesDeviceSettingsStorage);
  private readonly offlineDeviceEnablement = inject(OfflineSalesDeviceEnablementService);
  private readonly offlinePack = inject(OfflinePackService);
  private readonly localeFormatting = inject(LocaleFormattingService);

  readonly isSubmitting = this.store.selectSignal(selectShopsSubmitting);
  readonly isLoadingDetails = this.store.selectSignal(selectShopsLoadingDetails);
  readonly serverError = this.store.selectSignal(selectShopsErrorMessage);
  readonly selectedShopDetails = this.store.selectSignal(selectSelectedShopDetails);
  readonly lastMutationType = this.store.selectSignal(selectShopsLastMutationType);
  readonly lastMutationSucceeded = this.store.selectSignal(selectShopsLastMutationSucceeded);

  readonly selectedShopRole = signal('');
  readonly selectedShopId = signal('');
  readonly details = computed(() => {
    const details = this.selectedShopDetails();
    return details?.shopId === this.selectedShopId() ? details : null;
  });
  readonly setupAccess = computed(() => shopSetupAccessFor(this.selectedShopId(), this.details()?.setupAccess));
  readonly licenceStatusKey = computed(() => shopSetupStatusKey(this.setupAccess()));
  readonly canEditProfile = computed(() => this.isSelectedShopOwner() &&
    !!this.setupAccess()?.writableProfileFields.length);
  readonly canEditTax = computed(() => this.isSelectedShopOwner() && this.setupAccess()?.canPrepareTax === true);
  /** Other members keep their read-only view. An owner in recovery sees only what they may correct. */
  readonly showTaxProfile = computed(() => !!this.details() &&
    (!this.isSelectedShopOwner() || this.setupAccess()?.canPrepareTax !== false));
  readonly canEditOperating = computed(() => this.isSelectedShopOwner() &&
    this.setupAccess()?.canEditOperatingSettings === true);
  readonly activeStep = signal(1);
  private readonly stepper = viewChild('stepper', { read: ElementRef<HTMLElement> });
  readonly isUpdatePending = signal(false);
  readonly isBankDetailsPending = signal(false);
  readonly isTaxProfilePending = signal(false);
  readonly taxProfileError = computed(() =>
    this.lastMutationType() === 'update-tax-profile' ? this.serverError() : '',
  );
  readonly taxProfileSaved = computed(
    () => this.lastMutationType() === 'update-tax-profile' && this.lastMutationSucceeded(),
  );
  readonly shopFormError = computed(() =>
    this.lastMutationType() === 'update-tax-profile' ? '' : this.serverError(),
  );
  readonly isOfflineEnablePending = signal(false);
  readonly offlineDeviceSettings = signal<OfflineSalesDeviceSettings | null>(null);
  readonly offlineDeviceLabel = signal('');
  readonly offlineEnablementErrorKey = signal('');
  /** The app's files for offline use, shared by every shop on this device. */
  readonly offlinePackStatus = this.offlinePack.status;
  readonly offlinePackNeedsUpdate = this.offlinePack.reloadRequired;
  readonly offlinePackVersion = computed(() => formatOfflinePackVersion(this.offlinePackStatus()));
  readonly offlineEnablementProgressKey = computed(() => offlineEnablementProgressKey(this.offlineDeviceEnablement.step()));
  readonly offlinePermitDisplay = computed(() => getOfflinePermitDisplayState(this.offlineDeviceSettings()));
  readonly offlinePermitNotice = computed(() => {
    if (!this.offlineDeviceSettings()?.enabled) return undefined;
    if (this.shopContext.scope()?.shopId === this.selectedShopId() && this.shopContext.dataRestricted()) return 'suspended';
    return this.offlineDeviceSettings()?.permitRefreshNotice;
  });
  readonly permitLastVerifiedLabel = computed(() => {
    if (!this.offlineDeviceSettings()?.enabled) return '';
    const verified = this.offlineDeviceSettings()?.permitAuthorityVerifiedAt;
    return verified ? this.localeFormatting.formatExactInstant(verified) : '';
  });
  readonly offlinePermitDeadlineLabel = computed(() => {
    const display = this.offlinePermitDisplay();
    return display.kind === 'deadline' ? this.localeFormatting.formatExactInstant(display.validUntil) : '';
  });
  readonly stepIcons = [
    { value: 1, icon: 'pi pi-shop' },
    { value: 2, icon: 'pi pi-credit-card' },
    { value: 3, icon: 'pi pi-wifi' },
    { value: 4, icon: 'pi pi-check' },
  ] as const;

  @Input() initialStep: 1 | 2 = 1;
  @Input({ required: true }) shops: readonly UserShop[] = [];
  @Output() readonly closeRequested = new EventEmitter<void>();

  readonly form = createManageShopForm(this.formBuilder);
  readonly bankForm = createManageBankForm(this.formBuilder);
  readonly progressSpinnerPt = { root: { class: 'manage-shop-spinner-root' } };
  /** Set once the owner edits the shop details and cleared when they are saved or another shop is chosen. */
  private hasUnsavedBasicInfo = false;

  roleLabelKey(role: string): string {
    const normalized = role.toLowerCase();
    return ['owner', 'manager', 'staff'].includes(normalized)
      ? `users.${normalized}`
      : 'shops.unknown';
  }

  constructor() {
    afterRenderEffect({
      write: () => {
        // Start each step at the top; ordinary field edits keep their scroll position.
        this.activeStep();
        const stepper = this.stepper()?.nativeElement;
        if (stepper) stepper.scrollTop = 0;
      },
    });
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
      // Details also refresh when the tax profile saves on its own; edits not yet saved in a step stay.
      if (!this.hasUnsavedBasicInfo) patchManageShopFormFromDetails(this.form, details);
      if (this.bankForm.pristine) patchManageBankFormFromDetails(this.bankForm, details);
    });
    effect(() => {
      const ok = this.lastMutationType() === 'update' && this.lastMutationSucceeded();
      if (this.isUpdatePending() && this.lastMutationType() === 'update' && !this.isSubmitting()) {
        this.isUpdatePending.set(false);
        if (ok) {
          this.hasUnsavedBasicInfo = false;
          if (this.canEditOperating()) this.activeStep.set(2);
        }
      }
    });
    effect(() => {
      if (this.isBankDetailsPending() && this.lastMutationType() === 'update-bank-details' && !this.isSubmitting()) {
        this.isBankDetailsPending.set(false);
        if (this.lastMutationSucceeded() && this.canEditOperating()) this.activeStep.set(3);
      }
    });
    effect(() => {
      if (this.isTaxProfilePending() && this.lastMutationType() === 'update-tax-profile' && !this.isSubmitting()) {
        this.isTaxProfilePending.set(false);
      }
    });
    effect(() => {
      if (this.activeStep() === 2 && !this.canEditOperating() && !this.isLoadingDetails()) this.activeStep.set(1);
    });
    effect(() => {
      const saved = this.offlineDeviceSettingsStorage.saved();
      if (saved && saved.shopId === this.selectedShopId()) this.offlineDeviceSettings.set(saved);
    });
    effect(() => {
      const shopId = this.selectedShopId();
      if (!shopId) {
        this.offlineDeviceSettings.set(null);
        this.offlineDeviceLabel.set('');
        return;
      }
      const settings = this.offlineDeviceSettingsStorage.loadSettings(shopId);
      this.offlineDeviceSettings.set(settings);
      this.offlineDeviceLabel.set(settings?.label ?? '');
    });
  }

  onOfflineStorageChange(event: StorageEvent): void {
    const settings = this.offlineDeviceSettings();
    if (settings && event.key === `intelibill.offlineSales.deviceSettings.v1:${settings.shopId}:${settings.deviceId}`) {
      this.offlineDeviceSettings.set(this.offlineDeviceSettingsStorage.loadSettings(settings.shopId));
    }
  }

  ngOnInit(): void {
    this.activeStep.set(this.initialStep);
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    if (!this.shops.length) return;
    const initialShopId = this.shops[0].shopId;
    this.form.controls.shopId.setValue(initialShopId);
    this.selectedShopId.set(initialShopId);
    this.updateSelectedRole(initialShopId);
    this.store.dispatch(ShopsActions.selectShop({ shopId: initialShopId }));
    this.store.dispatch(ShopsActions.loadShopDetailsRequested({ shopId: initialShopId }));
    void this.networkStatus.checkConnectivity();
  }

  onClose(): void {
    if (!this.isSubmitting()) this.closeRequested.emit();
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

  onShopSelectionChange(): void {
    const shopId = this.form.controls.shopId.value;
    if (!shopId) return;
    if (this.isSubmitting() || this.isLoadingDetails()) {
      this.form.controls.shopId.setValue(this.selectedShopId());
      return;
    }
    this.selectedShopId.set(shopId);
    this.updateSelectedRole(shopId);
    this.activeStep.set(1);
    this.isUpdatePending.set(false);
    this.isBankDetailsPending.set(false);
    this.isTaxProfilePending.set(false);
    this.offlineEnablementErrorKey.set('');
    this.hasUnsavedBasicInfo = false;
    this.bankForm.markAsPristine();
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.store.dispatch(ShopsActions.selectShop({ shopId }));
    this.store.dispatch(ShopsActions.loadShopDetailsRequested({ shopId }));
    void this.networkStatus.checkConnectivity();
  }

  refreshAccess(): void {
    const shopId = this.selectedShopId();
    if (shopId && !this.isSubmitting() && !this.isLoadingDetails()) {
      this.store.dispatch(ShopsActions.loadShopDetailsRequested({ shopId }));
    }
  }

  onContinueToOfflineBilling(): void {
    if (this.isSubmitting() || this.isLoadingDetails() || !this.isSelectedShopOwnerOrManager()) return;
    this.offlineEnablementErrorKey.set('');
    this.activeStep.set(3);
  }

  onSubmit(): void {
    if (this.isSubmitting() || this.isLoadingDetails()) return;
    if (!this.isSelectedShopOwner()) {
      this.store.dispatch(ShopsActions.updateShopFailed({ errorMessage: 'errors.shops.onlyOwnersCanUpdate' }));
      return;
    }
    const details = this.details();
    const access = this.setupAccess();
    if (!details || !access || !this.canEditProfile()) return;
    const payload = mapSetupProfileRequest(this.form, details, access.writableProfileFields);
    const invalid = access.writableProfileFields.some(field => field !== 'gstNumber' && this.form.controls[field].invalid);
    if (invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.isUpdatePending.set(true);
    this.store.dispatch(ShopsActions.updateShopRequested({ shopId: details.shopId, payload }));
  }

  onSaveBankDetails(): void {
    if (this.isSubmitting() || this.isLoadingDetails() || !this.canEditOperating()) return;
    if (this.bankForm.invalid) {
      this.bankForm.markAllAsTouched();
      return;
    }
    const shopId = this.selectedShopId();
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.isBankDetailsPending.set(true);
    this.store.dispatch(ShopsActions.updateShopBankDetailsRequested({ shopId, payload: mapManageBankFormToUpdateBankDetailsRequest(this.bankForm) }));
  }

  onSaveTaxProfile(payload: UpdateShopTaxProfileRequest): void {
    if (this.isSubmitting() || this.isLoadingDetails()) return;
    if (!this.isSelectedShopOwner()) {
      this.store.dispatch(ShopsActions.updateShopTaxProfileFailed({ errorMessage: 'errors.shops.onlyOwnersCanUpdate' }));
      return;
    }
    if (!this.canEditTax()) return;
    const shopId = this.selectedShopId();
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.isTaxProfilePending.set(true);
    this.store.dispatch(ShopsActions.updateShopTaxProfileRequested({ shopId, payload }));
  }

  onOperatingSettingsRefused(refusal: ShopLicenceRefusal): void {
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.store.dispatch(ShopsActions.shopLicenceRefused({ ...refusal }));
  }

  onSkipBankDetails(): void {
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.activeStep.set(3);
  }

  onPreviousStep(): void {
    if (this.isSubmitting() || this.isLoadingDetails()) return;
    const previousStep = this.activeStep() - 1;
    if (previousStep === 2 && !this.canEditOperating()) this.activeStep.set(1);
    else if (previousStep >= 1) this.activeStep.set(previousStep);
  }

  onStepIconClick(targetStep: number): void {
    if (this.isSubmitting() || this.isLoadingDetails() || targetStep >= this.activeStep() || targetStep < 1) return;
    if (targetStep !== 2 || this.canEditOperating()) this.activeStep.set(targetStep);
  }

  onDone(): void {
    this.closeRequested.emit();
  }
  isSelectedShopOwner(): boolean {
    return this.selectedShopRole().toLowerCase() === 'owner';
  }

  isSelectedShopOwnerOrManager(): boolean {
    const role = this.selectedShopRole().toLowerCase();
    return role === 'owner' || role === 'manager';
  }

  canEnableOfflineBilling(): boolean {
    return this.isSelectedShopOwnerOrManager() && this.setupAccess()?.hasOperatingAccess === true && this.networkStatus.canReachApi();
  }

  offlineReadinessState(): 'enabled' | 'needsSetup' {
    return getOfflineReadinessState(this.form.controls.shopId.value, this.offlineDeviceSettings());
  }

  /** Enabled here, but the app's files for offline use were last found incomplete. */
  isOfflinePackIncomplete(): boolean {
    return this.offlineReadinessState() === 'enabled' && this.offlinePackStatus()?.state === 'incomplete';
  }

  offlineSnapshotAgeLabel(): string {
    return formatOfflineSnapshotAgeLabel(this.offlineDeviceSettings()?.lastCompleteSnapshotAt);
  }

  offlineInvoiceRemainingCount(): number | null {
    return getOfflineInvoiceRemainingCount(this.offlineDeviceSettings());
  }

  onSaveOfflineDeviceLabel(): void {
    const shopId = this.form.controls.shopId.value;
    if (!shopId) return;
    const next = this.offlineDeviceSettingsStorage.updateSettings(shopId, (current) => ({ ...current, label: this.offlineDeviceLabel().trim() }));
    this.offlineDeviceSettings.set(next);
  }

  async onEnableOfflineBilling(): Promise<void> {
    if (this.isSubmitting() || this.isLoadingDetails() || this.isOfflineEnablePending()) return;
    const shopId = this.form.controls.shopId.value;
    if (!shopId) return;
    if (!this.isSelectedShopOwnerOrManager() || this.setupAccess()?.hasOperatingAccess !== true) return;
    await this.networkStatus.checkConnectivity();
    if (shopId !== this.selectedShopId() || this.setupAccess()?.hasOperatingAccess !== true) return;
    if (!this.networkStatus.canReachApi()) {
      this.offlineEnablementErrorKey.set('offlineSalesDevice.errors.apiUnreachable');
      return;
    }
    this.isOfflineEnablePending.set(true);
    this.offlineEnablementErrorKey.set('');
    try {
      const result = await this.offlineDeviceEnablement.enableForShop(shopId, this.offlineDeviceLabel().trim());
      if (!result.ok) {
        this.offlineEnablementErrorKey.set(offlineEnablementErrorKeyForReason(result.reason, result.errorCode, result.packFailure));
        return;
      }
      this.offlineDeviceSettings.set(result.settings);
      this.offlineDeviceLabel.set(result.settings.label);
    } finally {
      this.isOfflineEnablePending.set(false);
    }
  }

  private updateSelectedRole(shopId: string): void {
    this.selectedShopRole.set(this.shops.find((shop) => shop.shopId === shopId)?.role ?? '');
  }
}
