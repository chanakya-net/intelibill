import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import {
  IbButtonDirective,
  IbDataTableComponent,
  IbErrorBannerComponent,
  IbSegmentedControlComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { catchError, of, switchMap } from 'rxjs';

import { ApiErrorMessageService } from '../../../../core/i18n/api-error-message.service';
import type {
  AggregateTurnoverBand,
  GstFilingFrequency,
  GstFilingProfileDto,
  GstFilingProfileRevisionDto,
} from '../../services/shop-gst-filing-profile.models';
import { ShopGstFilingProfileService } from '../../services/shop-gst-filing-profile.service';
import { type ShopLicenceRefusal, shopLicenceRefusal, shopSecurityRefusal } from '../../services/shop-setup-access';
import {
  EARLIEST_GST_REGISTRATION_DATE,
  MAX_GST_FILING_REASON_LENGTH,
  buildGstFilingHistoryColumns,
  buildInForceSummary,
  buildTurnoverBandOptions,
  currentMonthInput,
  initialFormValuesFromProfile,
  isQuarterStartMonth,
  monthToEffectiveFrom,
} from './shop-gst-filing-profile-form.helper';

interface LoadTarget {
  readonly shopId: string;
  readonly scope: string;
  readonly activeShopId: string | null;
  readonly role: string;
}

@Component({
  selector: 'app-shop-gst-filing-profile',
  standalone: true,
  imports: [IbButtonDirective, IbDataTableComponent, IbErrorBannerComponent, IbSegmentedControlComponent, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-gst-filing-profile.component.html',
  styleUrl: './shop-gst-filing-profile.component.scss',
})
export class ShopGstFilingProfileComponent {
  private readonly api = inject(ShopGstFilingProfileService);
  private readonly errorMessages = inject(ApiErrorMessageService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  readonly maxReasonLength = MAX_GST_FILING_REASON_LENGTH;
  readonly minRegistrationDate = EARLIEST_GST_REGISTRATION_DATE;
  readonly shopId = input.required<string>();
  readonly canEdit = input(false);
  readonly disabled = input(false);
  readonly licenceRefused = output<ShopLicenceRefusal>();

  readonly state = signal<GstFilingProfileDto | null>(null);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly errorKey = signal('');
  readonly saved = signal(false);

  readonly effectiveMonth = signal(currentMonthInput());
  readonly filingFrequency = signal<GstFilingFrequency>('Monthly');
  readonly turnoverBand = signal<AggregateTurnoverBand>('UpToFiveCrore');
  readonly registrationDate = signal('');
  readonly reason = signal('');
  readonly confirmed = signal(false);

  private loadedScope = '';
  private readonly activeLang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  readonly isActive = computed(() => this.shopId() === this.api.activeShopId());
  readonly isOwner = computed(() => this.canEdit() && this.api.role() === 'owner');
  readonly quarterlyDisabled = computed(() => this.turnoverBand() === 'AboveFiveCrore');
  readonly formDisabled = computed(
    () => !this.isOwner() || !this.isActive() || this.disabled() || this.loading() || this.saving(),
  );
  readonly effectiveFromDate = computed(() => monthToEffectiveFrom(this.effectiveMonth()));
  readonly showQuarterHint = computed(
    () =>
      this.filingFrequency() === 'Quarterly' &&
      this.effectiveMonth().length > 0 &&
      !isQuarterStartMonth(this.effectiveMonth()),
  );
  readonly inForceSummary = computed(() => buildInForceSummary(this.state()));
  readonly bandOptions = computed(() => {
    this.activeLang();
    return buildTurnoverBandOptions(this.transloco);
  });
  readonly historyColumns = computed(() =>
    buildGstFilingHistoryColumns(this.transloco, this.activeLang() || 'en-IN'),
  );
  readonly canSave = computed(() => {
    const trimmedReason = this.reason().trim();
    return (
      !!this.state() &&
      !this.formDisabled() &&
      !!this.effectiveFromDate() &&
      !(this.quarterlyDisabled() && this.filingFrequency() === 'Quarterly') &&
      trimmedReason.length > 0 &&
      trimmedReason.length <= MAX_GST_FILING_REASON_LENGTH &&
      this.confirmed() &&
      this.loadedScope === this.api.scopeIdentity()
    );
  });

  readonly trackRevision = (row: GstFilingProfileRevisionDto): number => row.revision;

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

  onMonthInput(event: Event): void {
    this.effectiveMonth.set((event.target as HTMLInputElement).value);
    this.clearFeedback();
  }

  onBandChange(band: AggregateTurnoverBand): void {
    if (this.formDisabled()) {
      return;
    }
    this.turnoverBand.set(band);
    if (band === 'AboveFiveCrore' && this.filingFrequency() === 'Quarterly') {
      this.filingFrequency.set('Monthly');
    }
    this.clearFeedback();
  }

  onFrequencySelect(frequency: GstFilingFrequency): void {
    if (this.formDisabled() || (frequency === 'Quarterly' && this.quarterlyDisabled())) {
      return;
    }
    this.filingFrequency.set(frequency);
    this.clearFeedback();
  }

  onRegistrationDateInput(event: Event): void {
    this.registrationDate.set((event.target as HTMLInputElement).value);
    this.clearFeedback();
  }

  onReasonInput(event: Event): void {
    this.reason.set((event.target as HTMLTextAreaElement).value);
    this.clearFeedback();
  }

  onConfirmChange(event: Event): void {
    this.confirmed.set((event.target as HTMLInputElement).checked);
    this.clearFeedback();
  }

  save(): void {
    const current = this.state();
    const effectiveFrom = this.effectiveFromDate();
    if (!current || !effectiveFrom || !this.canSave()) {
      return;
    }

    const shopId = this.shopId();
    const scope = this.api.scopeIdentity();
    const trimmedRegDate = this.registrationDate().trim();

    this.saving.set(true);
    this.errorKey.set('');
    this.saved.set(false);

    this.api
      .declare(shopId, {
        effectiveFrom,
        filingFrequency: this.filingFrequency(),
        turnoverBand: this.turnoverBand(),
        registrationDate: trimmedRegDate.length > 0 ? trimmedRegDate : null,
        expectedRevision: current.latestRevision,
        reason: this.reason().trim(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          if (shopId !== this.shopId() || scope !== this.api.scopeIdentity()) {
            return;
          }
          this.applyLoaded(updated);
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

  private clearFeedback(): void {
    this.saved.set(false);
    this.errorKey.set('');
  }

  private applyLoaded(loaded: GstFilingProfileDto): void {
    const initial = initialFormValuesFromProfile(loaded);
    this.state.set(loaded);
    this.filingFrequency.set(initial.filingFrequency);
    this.turnoverBand.set(initial.turnoverBand);
    this.effectiveMonth.set(initial.effectiveMonth);
    this.registrationDate.set(initial.registrationDate);
    this.reason.set('');
    this.confirmed.set(false);
  }

  private loadForTarget(target: LoadTarget) {
    this.state.set(null);
    this.saving.set(false);
    this.errorKey.set('');
    this.saved.set(false);
    this.loadedScope = target.scope;

    if (!target.shopId || target.shopId !== target.activeShopId || !['owner', 'manager'].includes(target.role)) {
      this.loading.set(false);
      return of(null);
    }

    this.loading.set(true);
    return this.api.get(target.shopId).pipe(
      switchMap((loaded) => {
        this.applyLoaded(loaded);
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
          this.errorKey.set('shops.settings.gstFiling.loadFailed');
        }
        return of(null);
      }),
    );
  }

  private handleSaveError(shopId: string, error: unknown): void {
    const refusal = error instanceof HttpErrorResponse ? shopLicenceRefusal(shopId, error.error) : null;
    if (refusal) {
      this.errorKey.set(refusal.errorMessage);
      this.licenceRefused.emit(refusal);
      return;
    }

    const localized = this.errorMessages.resolve(error, { fallbackKey: 'shops.settings.gstFiling.saveFailed' });
    this.errorKey.set(localized.messageKey);
  }
}
