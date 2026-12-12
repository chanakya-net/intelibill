import type { SimpleChange } from '@angular/core';
import type { FormBuilder, FormControl, FormGroup } from '@angular/forms';

import type {
  ShopDetailsDto,
  UpdateBankDetailsRequest,
  UpdateShopRequest,
} from '../../services/shop.service';
import type { ShopProfileField } from '../../services/shop-setup-access';
import { InputValidators } from '../../../../shared/forms/input-validation';

export type ManageShopFormGroup = FormGroup<{
  shopId: FormControl<string>;
  name: FormControl<string>;
  address: FormControl<string>;
  city: FormControl<string>;
  state: FormControl<string>;
  pincode: FormControl<string>;
  contactPerson: FormControl<string>;
  mobileNumber: FormControl<string>;
  gstNumber: FormControl<string>;
}>;

export type ManageShopBankFormGroup = FormGroup<{
  bankName: FormControl<string>;
  accountNumber: FormControl<string>;
  accountType: FormControl<string>;
  ifscCode: FormControl<string>;
  accountHolderName: FormControl<string>;
}>;

export function createManageShopForm(formBuilder: FormBuilder): ManageShopFormGroup {
  return formBuilder.nonNullable.group({
    shopId: ['', InputValidators.requiredText()],
    name: ['', InputValidators.requiredText(120)],
    address: ['', InputValidators.requiredText(320)],
    city: ['', InputValidators.requiredText(120)],
    state: ['', InputValidators.requiredText(120)],
    pincode: ['', InputValidators.requiredText(16)],
    contactPerson: ['', InputValidators.optionalText(120)],
    mobileNumber: ['', InputValidators.optionalText(32)],
    gstNumber: ['', InputValidators.gstNumber()],
  });
}

export function createManageBankForm(formBuilder: FormBuilder): ManageShopBankFormGroup {
  return formBuilder.nonNullable.group({
    bankName: ['', InputValidators.optionalText(120)],
    accountNumber: ['', InputValidators.optionalText(50)],
    accountType: [''],
    ifscCode: ['', InputValidators.ifscCode()],
    accountHolderName: ['', InputValidators.optionalText(120)],
  });
}

export function patchManageShopFormsFromDetails(
  form: ManageShopFormGroup,
  bankForm: ManageShopBankFormGroup,
  details: ShopDetailsDto,
): void {
  patchManageShopFormFromDetails(form, details);
  patchManageBankFormFromDetails(bankForm, details);
}

export function patchManageShopFormFromDetails(form: ManageShopFormGroup, details: ShopDetailsDto): void {
  form.patchValue({
    name: details.name,
    address: details.address,
    city: details.city,
    state: details.state,
    pincode: details.pincode,
    contactPerson: details.contactPerson ?? '',
    mobileNumber: details.mobileNumber ?? '',
    gstNumber: details.gstNumber ?? '',
  });
}

export function patchManageBankFormFromDetails(bankForm: ManageShopBankFormGroup, details: ShopDetailsDto): void {
  bankForm.patchValue({
    bankName: details.bankName ?? '',
    accountNumber: details.bankAccountNumber ?? '',
    accountType: details.bankAccountType ?? '',
    ifscCode: details.ifscCode ?? '',
    accountHolderName: details.accountHolderName ?? '',
  });
}

export function mapManageShopFormToUpdateShopRequest(form: ManageShopFormGroup): UpdateShopRequest {
  return {
    name: form.controls.name.value.trim(),
    address: form.controls.address.value.trim(),
    city: form.controls.city.value.trim(),
    state: form.controls.state.value.trim(),
    pincode: form.controls.pincode.value.trim(),
    contactPerson: toOptionalTrimmed(form.controls.contactPerson.value),
    mobileNumber: toOptionalTrimmed(form.controls.mobileNumber.value),
    gstNumber: toOptionalTrimmed(form.controls.gstNumber.value),
  };
}

/** The full PUT still carries the protected values from the selected shop's latest saved profile. */
export function mapSetupProfileRequest(
  form: ManageShopFormGroup,
  saved: Pick<ShopDetailsDto, ShopProfileField>,
  fields: readonly ShopProfileField[],
): UpdateShopRequest {
  const draft = mapManageShopFormToUpdateShopRequest(form);
  const read = <K extends ShopProfileField>(field: K) =>
    fields.includes(field) ? draft[field] : saved[field];
  return {
    name: read('name'),
    address: read('address'),
    city: read('city'),
    state: read('state'),
    pincode: read('pincode'),
    contactPerson: read('contactPerson') ?? undefined,
    mobileNumber: read('mobileNumber') ?? undefined,
    // GSTIN is edited through the tax section in this UI.
    gstNumber: saved.gstNumber ?? undefined,
  };
}

export function mapManageBankFormToUpdateBankDetailsRequest(
  bankForm: ManageShopBankFormGroup,
): UpdateBankDetailsRequest {
  return {
    bankName: toOptionalTrimmed(bankForm.controls.bankName.value),
    accountNumber: toOptionalTrimmed(bankForm.controls.accountNumber.value),
    accountType: toOptionalTrimmed(bankForm.controls.accountType.value),
    ifscCode: toOptionalTrimmed(bankForm.controls.ifscCode.value),
    accountHolderName: toOptionalTrimmed(bankForm.controls.accountHolderName.value),
  };
}

export function toOptionalTrimmed(value: string): string | undefined {
  const normalized = value.trim();
  return normalized.length > 0 ? normalized : undefined;
}

/** Whether a details input now holds a different shop than before, so its form must reset whatever was typed. */
export function isAnotherShop(change: SimpleChange): boolean {
  const previous = change.previousValue as ShopDetailsDto | null | undefined;
  const current = change.currentValue as ShopDetailsDto | null | undefined;
  return previous?.shopId !== current?.shopId;
}

export type ShopSettingsTab = 'general' | 'tax' | 'bank' | 'operations' | 'accounting' | 'offline-team';

export const SHOP_SETTINGS_TABS: readonly { readonly id: ShopSettingsTab; readonly labelKey: string }[] = [
  { id: 'general', labelKey: 'shops.settings.tabs.general' },
  { id: 'tax', labelKey: 'shops.settings.tabs.tax' },
  { id: 'bank', labelKey: 'shops.settings.tabs.bank' },
  { id: 'operations', labelKey: 'shops.settings.tabs.operations' },
  { id: 'accounting', labelKey: 'shops.settings.tabs.accounting' },
  { id: 'offline-team', labelKey: 'shops.settings.tabs.offlineTeam' },
];

const VALID_SHOP_SETTINGS_TABS: ReadonlySet<string> = new Set(SHOP_SETTINGS_TABS.map((t) => t.id));

export function parseShopSettingsTab(value: string | null | undefined): ShopSettingsTab | null {
  return value && VALID_SHOP_SETTINGS_TABS.has(value) ? (value as ShopSettingsTab) : null;
}
