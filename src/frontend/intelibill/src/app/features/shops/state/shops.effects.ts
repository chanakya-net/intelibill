import { inject, Injectable } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { EMPTY, catchError, exhaustMap, from, map, of, switchMap, tap } from 'rxjs';

import { ShopSetupSecurityEvents } from '../services/shop-setup-security-events';
import { setupLicenceError, shopLicenceRefusal } from '../services/shop-setup-access';
import type { ApiErrorPayload } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { type LeaveReadiness, ShopContextService } from '../../../core/context/shop-context.service';
import { ShopService } from '../services/shop.service';
import { ShopsActions } from './shops.actions';

@Injectable()
export class ShopsEffects {
  private readonly actions$ = inject(Actions);
  private readonly shopService = inject(ShopService);
  private readonly authService = inject(AuthService);
  private readonly shopContext = inject(ShopContextService);

  private readonly setupSecurity = inject(ShopSetupSecurityEvents);

  readonly withdrawSuspendedSetup$ = createEffect(() => this.actions$.pipe(
    ofType(ShopsActions.shopLicenceRefused, ShopsActions.loadShopDetailsFailed, ShopsActions.updateShopFailed,
      ShopsActions.updateShopBankDetailsFailed, ShopsActions.updateShopTaxProfileFailed),
    tap(({ shopId, securitySuspended }) => {
      if (shopId && securitySuspended) this.setupSecurity.refuse(shopId);
    }),
  ), { dispatch: false });

  readonly loadShops$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.loadShopsRequested),
      switchMap(() =>
        this.shopService.getMyShops().pipe(
          map((shops) => ShopsActions.loadShopsSucceeded({ shops })),
          catchError(() =>
            of(
              ShopsActions.loadShopsFailed({
                errorMessage: 'errors.shops.unableToLoadShops',
              })
            )
          )
        )
      )
    )
  );

  readonly loadShopDetails$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.loadShopDetailsRequested),
      switchMap(({ shopId }) =>
        this.shopService.getShopDetails(shopId).pipe(
          map((details) => ShopsActions.loadShopDetailsSucceeded({ details })),
          catchError((error: { error?: ApiErrorPayload }) =>
            of(
              ShopsActions.loadShopDetailsFailed({
                errorMessage: getShopDetailsErrorMessage(error.error), shopId,
                ...setupMutationRefusal(shopId, error.error),
              })
            )
          )
        )
      )
    )
  );

  readonly loadActiveShopDetailsAfterShopsLoad$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.loadShopsSucceeded),
      switchMap(({ shops }) => {
        // The shop this device is working in, which after a switch is not the default one. The
        // default is only the fallback for a session that has not been scoped yet.
        const activeShopId = this.authService.session()?.activeShopId ?? null;
        const activeShop =
          shops.find((shop) => shop.shopId === activeShopId) ??
          shops.find((shop) => shop.isDefault) ??
          shops[0];
        if (!activeShop) {
          return EMPTY;
        }

        return of(ShopsActions.loadShopDetailsRequested({ shopId: activeShop.shopId }));
      })
    )
  );

  /** Creating a shop moves this device into it, so it waits for the same readiness as a switch. */
  readonly createShop$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.createShopRequested),
      switchMap(({ payload }) =>
        from(this.shopContext.prepareToLeave()).pipe(
          switchMap((readiness) =>
            readiness.ok
              ? this.shopService.createShop(payload).pipe(
                  map(() => ShopsActions.createShopSucceeded()),
                  catchError((error: { error?: ApiErrorPayload }) =>
                    of(
                      ShopsActions.createShopFailed({
                        errorMessage: getShopMutationErrorMessage(error.error),
                      })
                    )
                  )
                )
              : of(ShopsActions.createShopFailed({ errorMessage: getLeaveRefusalMessage(readiness) }))
          )
        )
      )
    )
  );

  readonly updateShop$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.updateShopRequested),
      switchMap(({ shopId, payload }) =>
        this.shopService.updateShop(shopId, payload).pipe(
          map((details) => ShopsActions.updateShopSucceeded({ details })),
          catchError((error: { error?: ApiErrorPayload }) =>
            of(
              ShopsActions.updateShopFailed({
                errorMessage: getShopMutationErrorMessage(error.error),
                ...setupMutationRefusal(shopId, error.error),
              })
            )
          )
        )
      )
    )
  );

  /**
   * A switch first saves this tab's drafts under the shop being left and waits for no owner-bound
   * write to be in flight; only then is the server asked to move the device. Installing the answer
   * resets every shop-scoped view and restarts the app at its root (`ShopContextService`), because
   * pages load their rows when they are created rather than when the scope changes.
   */
  readonly switchActiveShop$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.switchActiveShopRequested),
      exhaustMap(({ shopId }) =>
        from(this.shopContext.prepareToLeave()).pipe(
          switchMap((readiness) =>
            readiness.ok
              ? this.shopService.switchActiveShop(shopId).pipe(
                  map(() => ShopsActions.switchActiveShopSucceeded({ shopId })),
                  catchError((error: { error?: ApiErrorPayload }) =>
                    of(
                      ShopsActions.switchActiveShopFailed({
                        errorMessage: getShopSwitchErrorMessage(error.error),
                      })
                    )
                  )
                )
              : of(ShopsActions.switchActiveShopFailed({ errorMessage: getLeaveRefusalMessage(readiness) }))
          )
        )
      )
    )
  );

  readonly setDefaultShop$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.setDefaultShopRequested),
      switchMap(({ shopId }) =>
        this.shopService.setDefaultShop(shopId).pipe(
          map(() => ShopsActions.setDefaultShopSucceeded()),
          catchError(() =>
            of(
              ShopsActions.setDefaultShopFailed({
                errorMessage: 'errors.shops.unableToSetDefaultStore',
              })
            )
          )
        )
      )
    )
  );

  readonly updateShopBankDetails$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.updateShopBankDetailsRequested),
      switchMap(({ shopId, payload }) =>
        this.shopService.updateBankDetails(shopId, payload).pipe(
          map((details) => ShopsActions.updateShopBankDetailsSucceeded({ details })),
          catchError((error: { error?: ApiErrorPayload }) =>
            of(
              ShopsActions.updateShopBankDetailsFailed({
                errorMessage: getBankDetailsErrorMessage(error.error),
                ...setupMutationRefusal(shopId, error.error),
              })
            )
          )
        )
      )
    )
  );

  readonly updateShopTaxProfile$ = createEffect(() =>
    this.actions$.pipe(
      ofType(ShopsActions.updateShopTaxProfileRequested),
      switchMap(({ shopId, payload }) =>
        this.shopService.updateTaxProfile(shopId, payload).pipe(
          map((details) => ShopsActions.updateShopTaxProfileSucceeded({ details })),
          catchError((error: { error?: ApiErrorPayload }) =>
            of(
              ShopsActions.updateShopTaxProfileFailed({
                errorMessage: getShopMutationErrorMessage(error.error, 'errors.shops.unableToUpdateTaxProfile'),
                ...setupMutationRefusal(shopId, error.error),
              })
            )
          )
        )
      )
    )
  );

  readonly refreshShopsAfterMutation$ = createEffect(() =>
    this.actions$.pipe(
      ofType(
        ShopsActions.createShopSucceeded,
        ShopsActions.setDefaultShopSucceeded,
        ShopsActions.updateShopSucceeded,
        ShopsActions.updateShopBankDetailsSucceeded,
        ShopsActions.updateShopTaxProfileSucceeded
      ),
      map(() => ShopsActions.loadShopsRequested())
    )
  );
}

function getShopDetailsErrorMessage(error: ApiErrorPayload | undefined): string {
  const licence = setupLicenceError(error);
  if (licence) return licence;
  const title = error?.title ?? '';

  if (title === 'Shop.MembershipNotFound') {
    return 'errors.shops.membershipNotFound';
  }

  if (title === 'Shop.ShopNotFound') {
    return 'errors.shops.shopNotFound';
  }

  return 'errors.shops.unableToLoadDetails';
}

function getShopSwitchErrorMessage(error: ApiErrorPayload | undefined): string {
  const title = error?.title ?? '';

  // The membership was withdrawn between loading the picker and using it.
  if (title === 'Shop.MembershipNotFound') {
    return 'errors.shops.membershipNotFound';
  }

  // This device's session is gone: signed out elsewhere, or revoked.
  if (title === 'Auth.SessionInvalidated' || title === 'Unauthorized' || title === 'Auth.Unauthorized') {
    return 'errors.auth.sessionVerificationFailed';
  }

  return 'errors.shops.unableToSwitchStore';
}

function getLeaveRefusalMessage(readiness: Exclude<LeaveReadiness, { ok: true }>): string {
  return readiness.reason === 'mutation-in-flight'
    ? 'errors.shops.switchBlockedByPendingOperation'
    : 'errors.shops.switchDraftSaveFailed';
}

function getBankDetailsErrorMessage(error: ApiErrorPayload | undefined): string {
  const licence = setupLicenceError(error);
  if (licence) return licence;
  const title = error?.title ?? '';

  if (title === 'Unauthorized' || title === 'Auth.Unauthorized') {
    return 'errors.auth.sessionVerificationFailed';
  }

  if (title === 'Shop.UserIsNotOwner') {
    return 'errors.shops.onlyOwnersCanUpdate';
  }

  if (title === 'Shop.IfscCodeInvalid') {
    return 'errors.shops.ifscCodeInvalid';
  }

  if (title === 'Shop.BankAccountTypeInvalid') {
    return 'errors.shops.bankAccountTypeInvalid';
  }

  return 'errors.shops.unableToUpdateBankDetails';
}

// A tax profile is refused for the first rule it breaks; each refusal says what to correct.
const TAX_PROFILE_ERROR_KEYS: Readonly<Record<string, string>> = {
  'Shop.GstLookupExpired': 'shops.createGst.expired',
  'Shop.TaxRegimeRequired': 'errors.shops.taxRegimeRequired',
  'Shop.StateCodeInvalid': 'errors.shops.stateCodeInvalid',
  'Shop.GstinRequiredForRegime': 'errors.shops.gstinRequiredForRegime',
  'Shop.GstinInvalid': 'errors.shops.gstinInvalid',
  'Shop.GstinStateMismatch': 'errors.shops.gstinStateMismatch',
  'Shop.GstinNotAllowedForUnregistered': 'errors.shops.gstinNotAllowedForUnregistered',
  'Shop.InvoiceSeriesCodeInvalid': 'errors.shops.invoiceSeriesCodeInvalid',
  'Shop.EInvoiceAttestationRequired': 'errors.shops.eInvoiceAttestationRequired',
  'Shop.LegalNameTooLong': 'errors.shops.legalNameTooLong',
  'Shop.GstinManagedByTaxProfile': 'errors.shops.gstinManagedByTaxProfile',
  'TaxProfile.CreditNoteSeriesCodeInvalid': 'apiErrors.taxProfileCreditNoteSeriesInvalid',
  'TaxProfile.SeriesCodesMustDiffer': 'apiErrors.taxProfileSeriesCodesMustDiffer',
  'TaxProfile.OfflineCutoverDraining': 'errors.shops.offlineCutoverDraining',
  'TaxProfile.ActiveOfflineLeasesRemain': 'errors.shops.activeOfflineLeasesRemain',
  'GstFilingProfile.RegistrationDateInFuture': 'errors.shops.registrationDateInFuture',
  'Invoice.SeriesRegistrationChanged': 'errors.invoice.seriesRegistrationChanged',
  'Invoice.SeriesRegisteredToAnotherShop': 'errors.invoice.seriesRegisteredToAnotherShop',
  'Invoice.SeriesNatureConflict': 'errors.invoice.seriesNatureConflict',
};

function getShopMutationErrorMessage(
  error: ApiErrorPayload | undefined,
  fallback = 'errors.shops.unableToUpdateShop',
): string {
  const licence = setupLicenceError(error);
  if (licence) return licence;
  const code = (error)?.code ?? '';
  const title = error?.title ?? '';

  if (title === 'Shop.SelectExistingShop') return 'shopSetup.selectExistingShop';
  if (TAX_PROFILE_ERROR_KEYS[code]) {
    return TAX_PROFILE_ERROR_KEYS[code];
  }
  if (TAX_PROFILE_ERROR_KEYS[title]) {
    return TAX_PROFILE_ERROR_KEYS[title];
  }

  if (title === 'Unauthorized' || title === 'Auth.Unauthorized') {
    return 'errors.auth.sessionVerificationFailed';
  }

  if (title === 'Shop.UserIsNotOwner') {
    return 'errors.shops.onlyOwnersCanUpdate';
  }

  return requiredShopFieldMessage(title, fallback);
}

function requiredShopFieldMessage(title: string, fallback: string): string {
  if (title === 'Shop.NameRequired') {
    return 'errors.shops.nameRequired';
  }

  if (title === 'Shop.AddressRequired') {
    return 'errors.shops.addressRequired';
  }

  if (title === 'Shop.CityRequired') {
    return 'errors.shops.cityRequired';
  }

  if (title === 'Shop.StateRequired') {
    return 'errors.shops.stateRequired';
  }

  if (title === 'Shop.PincodeRequired') {
    return 'errors.shops.pincodeRequired';
  }

  return fallback;
}


function setupMutationRefusal(shopId: string, error?: ApiErrorPayload) {
  const refusal = shopLicenceRefusal(shopId, error);
  return refusal ? { shopId, licenceRefused: true, securitySuspended: refusal.securitySuspended } : {};
}
