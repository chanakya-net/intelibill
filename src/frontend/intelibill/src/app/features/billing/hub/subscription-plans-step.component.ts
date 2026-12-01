import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowRight, LucideRefreshCw, LucideSparkles } from '@lucide/angular';
import { finalize, firstValueFrom } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { BillingPlansService, type PublishedPlan } from '../plans/billing-plans.service';
import type { BillingAccount } from '../services/billing-account.models';
import type { ShopSubscriptionStatus } from '../status/subscription-status.models';
import { ShopTrialDrafts } from '../trial/shop-trial-drafts';
import {
  ShopTrialService,
  type TrialAcceptance,
  type TrialOperation,
  type TrialPreview,
} from '../trial/shop-trial.service';
import { formatFriendlyBillingDate } from './subscription-date.util';

@Component({
  selector: 'app-subscription-plans-step',
  standalone: true,
  imports: [
    RouterLink,
    TranslocoPipe,
    LocaleMoneyPipe,
    IbButtonDirective,
    IbTagComponent,
    PageSkeletonComponent,
    LucideArrowRight,
    LucideRefreshCw,
    LucideSparkles,
  ],
  templateUrl: './subscription-plans-step.component.html',
  styleUrls: ['../_billing-shared.scss', './_subscription-hub.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubscriptionPlansStepComponent {
  private readonly trialApi = inject(ShopTrialService);
  private readonly trialDrafts = inject(ShopTrialDrafts);
  private readonly plansApi = inject(BillingPlansService);
  private readonly context = inject(ShopContextService);
  private readonly locale = inject(LocalizationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly selectedAccount = input<BillingAccount | null>(null);
  readonly shopLinked = input(false);
  readonly shopStatus = input<ShopSubscriptionStatus | null>(null);
  readonly isShopOwner = input(false);
  readonly activeShopName = input('');

  readonly activated = output<void>();
  readonly goToStep = output<'account' | 'permission'>();

  protected readonly trialPreview = signal<TrialPreview | null>(null);
  protected readonly trialDraft = signal<TrialAcceptance | null>(null);
  protected readonly trialOperation = signal<TrialOperation | null>(null);
  protected readonly trialChecked = signal(false);
  protected readonly trialBusy = signal(false);
  protected readonly trialError = signal('');

  protected readonly plans = signal<readonly PublishedPlan[]>([]);
  protected readonly plansLoading = signal(false);
  protected readonly plansUnavailable = signal(false);
  protected readonly cycle = signal<'Month' | 'Year'>('Month');

  private loadedScope: ShopScope | null = null;
  private pollTimer?: ReturnType<typeof setTimeout>;

  protected readonly setupComplete = computed(() => !!this.selectedAccount() && this.shopLinked());

  protected readonly showTrialSection = computed(() => {
    if (!this.isShopOwner()) {
      return false;
    }
    const status = this.shopStatus();
    return !status?.term || status.state === 'PendingActivation';
  });

  protected readonly nextIncompleteStep = computed<'account' | 'permission'>(() =>
    this.selectedAccount() ? 'permission' : 'account',
  );

  constructor() {
    effect((cleanup) => {
      const scope = this.context.scope();
      const canTry = this.showTrialSection();
      untracked(() => {
        if (canTry && scope?.shopId) {
          this.loadTrial(scope);
        } else {
          this.clearTrialState();
        }
      });
      cleanup(() => clearTimeout(this.pollTimer));
    });

    this.loadPlans();
  }

  protected friendlyDate(value: string | null | undefined): string {
    return formatFriendlyBillingDate(value, this.locale.currentLanguage()) ?? '';
  }

  protected rupees(paise: number | null): number | null {
    return paise === null ? null : paise / 100;
  }

  protected setCycle(next: 'Month' | 'Year'): void {
    this.cycle.set(next);
  }

  protected onTrialCheckedChange(event: Event): void {
    this.trialChecked.set((event.target as HTMLInputElement).checked);
  }

  protected reloadPlans(): void {
    this.loadPlans();
  }

  protected confirmTrial(): void {
    const scope = this.context.scope();
    const preview = this.trialPreview();
    if (
      !scope?.shopId ||
      this.loadedScope?.epoch !== scope.epoch ||
      preview?.shopId !== scope.shopId ||
      !preview.eligible ||
      !preview.policy ||
      !this.trialChecked() ||
      this.trialDraft() ||
      this.trialBusy()
    ) {
      return;
    }
    try {
      const saved = this.trialDrafts.freeze(scope, preview.policy);
      this.trialDraft.set(saved.acceptance);
      this.trialChecked.set(false);
      void this.sendTrial(scope, saved.acceptance, saved.created);
    } catch {
      this.trialError.set('billing.trial.storageUnavailable');
    }
  }

  protected retryTrial(): void {
    const scope = this.context.scope();
    const draft = this.trialDraft();
    if (scope?.shopId && this.loadedScope?.epoch === scope.epoch && draft && !this.trialBusy()) {
      void this.sendTrial(scope, draft, true);
    }
  }

  protected reloadTrial(): void {
    const scope = this.context.scope();
    if (scope?.shopId) {
      this.loadTrial(scope);
    }
  }

  private clearTrialState(): void {
    clearTimeout(this.pollTimer);
    this.trialPreview.set(null);
    this.trialDraft.set(null);
    this.trialOperation.set(null);
    this.trialChecked.set(false);
    this.trialError.set('');
    this.trialBusy.set(false);
  }

  private current(scope: ShopScope): boolean {
    return !this.destroyRef.destroyed && this.context.isCurrent(scope) && this.context.epoch() === scope.epoch;
  }

  private loadTrial(scope: ShopScope): void {
    this.loadedScope = scope;
    this.clearTrialState();
    try {
      const draft = this.trialDrafts.read(scope);
      this.trialDraft.set(draft);
      if (draft) {
        void this.sendTrial(scope, draft, false);
      } else {
        void this.readTrialPreview(scope);
      }
    } catch {
      this.trialError.set('billing.trial.storageUnavailable');
    }
  }

  private async readTrialPreview(scope: ShopScope): Promise<void> {
    this.trialBusy.set(true);
    try {
      const preview = await firstValueFrom(this.trialApi.preview(scope).pipe(takeUntilDestroyed(this.destroyRef)));
      if (this.current(scope) && preview.shopId === scope.shopId) {
        this.trialPreview.set(preview);
      }
    } catch (error) {
      if (this.current(scope)) {
        this.trialError.set(this.trialRequestError(error));
      }
    } finally {
      if (this.current(scope)) {
        this.trialBusy.set(false);
      }
    }
  }

  private async sendTrial(scope: ShopScope, draft: TrialAcceptance, post: boolean): Promise<void> {
    clearTimeout(this.pollTimer);
    this.trialBusy.set(true);
    this.trialError.set('');
    try {
      const req = post ? this.trialApi.accept(scope, draft) : this.trialApi.recover(scope, draft.operationKey);
      const result = await firstValueFrom(req.pipe(takeUntilDestroyed(this.destroyRef)));
      if (!this.current(scope)) {
        return;
      }
      if (result.operationKey !== draft.operationKey) {
        throw new Error('Invalid trial operation');
      }
      this.settleTrial(scope, result);
    } catch (error) {
      if (this.current(scope)) {
        this.trialError.set(this.trialRequestError(error));
      }
    } finally {
      if (this.current(scope)) {
        this.trialBusy.set(false);
      }
    }
  }

  private settleTrial(scope: ShopScope, result: TrialOperation): void {
    this.trialOperation.set(result);
    if (result.status === 'Pending') {
      this.pollTimer = setTimeout(() => {
        const draft = this.trialDraft();
        if (draft && this.current(scope)) {
          void this.sendTrial(scope, draft, false);
        }
      }, 1500);
      return;
    }
    try {
      this.trialDrafts.settle(scope, result.operationKey);
      this.trialDraft.set(this.trialDrafts.read(scope));
      this.trialPreview.set(null);
      if (result.status === 'Applied') {
        this.activated.emit();
      }
    } catch {
      this.trialError.set('billing.trial.storageUnavailable');
    }
  }

  private trialRequestError(error: unknown): string {
    return error instanceof HttpErrorResponse && error.status === 403
      ? 'billing.trial.ownerRequired'
      : this.trialDraft()
        ? 'billing.trial.outcomeUnknown'
        : 'billing.unavailable';
  }

  private loadPlans(): void {
    if (this.plansLoading()) {
      return;
    }
    this.plansLoading.set(true);
    this.plansUnavailable.set(false);
    this.plansApi
      .list(null)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.plansLoading.set(false)),
      )
      .subscribe({
        next: (page) => this.plans.set(page.items),
        error: () => this.plansUnavailable.set(true),
      });
  }
}
