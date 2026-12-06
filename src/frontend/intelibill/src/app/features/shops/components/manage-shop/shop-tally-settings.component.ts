import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { catchError, of, switchMap } from 'rxjs';

import { ApiErrorMessageService } from '../../../../core/i18n/api-error-message.service';
import {
  type ShopLicenceRefusal,
  shopLicenceRefusal,
  shopSecurityRefusal,
} from '../../services/shop-setup-access';
import {
  ShopTallySettingsService,
  type ShopTallySettings,
} from '../../services/shop-tally-settings.service';

const MAX_COMPANY_NAME_LENGTH = 100;
const CONTROL_CHAR_PATTERN = /[\p{Cc}]/u;

interface LoadTarget {
  readonly shopId: string;
  readonly scope: string;
  readonly activeShopId: string | null;
  readonly role: string;
}

@Component({
  selector: 'app-shop-tally-settings',
  standalone: true,
  imports: [IbButtonDirective, IbErrorBannerComponent, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-tally-settings.component.html',
})
export class ShopTallySettingsComponent {
  private readonly api = inject(ShopTallySettingsService);
  private readonly errorMessages = inject(ApiErrorMessageService);
  private readonly destroyRef = inject(DestroyRef);

  readonly maxCompanyNameLength = MAX_COMPANY_NAME_LENGTH;
  readonly shopId = input.required<string>();
  readonly canEdit = input(false);
  readonly disabled = input(false);
  readonly licenceRefused = output<ShopLicenceRefusal>();

  readonly state = signal<ShopTallySettings | null>(null);
  readonly companyNameInput = signal('');
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly errorKey = signal('');
  readonly saved = signal(false);

  private loadedScope = '';

  readonly isActive = computed(() => this.shopId() === this.api.activeShopId());
  readonly isOwner = computed(() => this.canEdit() && this.api.role() === 'owner');
  readonly companyNameTooLong = computed(
    () => this.companyNameInput().trim().length > MAX_COMPANY_NAME_LENGTH,
  );
  readonly companyNameHasControlChars = computed(() =>
    CONTROL_CHAR_PATTERN.test(this.companyNameInput()),
  );
  readonly validationErrorKey = computed(() => {
    if (this.companyNameHasControlChars()) {
      return 'apiErrors.tallyCompanyNameInvalid';
    }
    if (this.companyNameTooLong()) {
      return 'apiErrors.tallyCompanyNameTooLong';
    }
    return '';
  });
  readonly formDisabled = computed(
    () => !this.isOwner() || !this.isActive() || this.disabled() || this.loading() || this.saving(),
  );
  readonly canSave = computed(
    () =>
      !!this.state() &&
      !this.formDisabled() &&
      !this.validationErrorKey() &&
      this.loadedScope === this.api.scopeIdentity(),
  );

  private readonly loadTarget = computed<LoadTarget>(() => ({
    shopId: this.shopId(),
    scope: this.api.scopeIdentity(),
    activeShopId: this.api.activeShopId(),
    role: this.api.role(),
  }));

  constructor() {
    toObservable(this.loadTarget)
      .pipe(
        switchMap((target) => this.loadForTarget(target)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();
  }

  onCompanyNameInput(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.companyNameInput.set(target.value);
    this.saved.set(false);
    this.errorKey.set('');
  }

  save(): void {
    const current = this.state();
    if (!current || !this.canSave()) {
      return;
    }

    const shopId = this.shopId();
    const scope = this.api.scopeIdentity();
    const trimmed = this.companyNameInput().trim();

    this.saving.set(true);
    this.errorKey.set('');
    this.saved.set(false);

    this.api
      .update(shopId, {
        companyName: trimmed.length > 0 ? trimmed : null,
        expectedVersion: current.version,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          if (shopId !== this.shopId() || scope !== this.api.scopeIdentity()) {
            return;
          }
          this.state.set(updated);
          this.companyNameInput.set(updated.companyName ?? '');
          this.saving.set(false);
          this.saved.set(true);
        },
        error: (error: unknown) => {
          if (shopId !== this.shopId() || scope !== this.api.scopeIdentity()) {
            return;
          }
          this.saving.set(false);
          this.handleSaveError(shopId, error);
        },
      });
  }

  private loadForTarget(target: LoadTarget) {
    this.state.set(null);
    this.companyNameInput.set('');
    this.saving.set(false);
    this.errorKey.set('');
    this.saved.set(false);
    this.loadedScope = target.scope;

    if (
      !target.shopId ||
      target.shopId !== target.activeShopId ||
      !['owner', 'manager'].includes(target.role)
    ) {
      this.loading.set(false);
      return of(null);
    }

    this.loading.set(true);
    return this.api.get(target.shopId).pipe(
      switchMap((loaded) => {
        this.state.set(loaded);
        this.companyNameInput.set(loaded.companyName ?? '');
        this.loadedScope = target.scope;
        this.loading.set(false);
        return of(loaded);
      }),
      catchError((error: unknown) => {
        this.loading.set(false);
        const refusal = shopSecurityRefusal(target.shopId, error);
        if (refusal) {
          this.errorKey.set(refusal.errorMessage);
          this.licenceRefused.emit(refusal);
        } else {
          this.errorKey.set('shops.settings.tally.loadFailed');
        }
        return of(null);
      }),
    );
  }

  private handleSaveError(shopId: string, error: unknown): void {
    const refusal =
      error instanceof HttpErrorResponse ? shopLicenceRefusal(shopId, error.error) : null;
    if (refusal) {
      this.errorKey.set(refusal.errorMessage);
      this.licenceRefused.emit(refusal);
      return;
    }

    const localized = this.errorMessages.resolve(error, {
      fallbackKey: 'shops.settings.tally.saveFailed',
    });
    this.errorKey.set(localized.messageKey);
  }
}
