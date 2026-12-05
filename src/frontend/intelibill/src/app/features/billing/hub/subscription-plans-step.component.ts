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
import { finalize } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { BillingPlansService, type PublishedPlan } from '../plans/billing-plans.service';
import type { BillingAccount } from '../services/billing-account.models';
import type { ShopSubscriptionStatus } from '../status/subscription-status.models';
import { formatFriendlyBillingDate } from './subscription-date.util';
import { SubscriptionTrialController } from './subscription-trial.controller';

@Component({
  selector: 'app-subscription-plans-step',
  standalone: true,
  providers: [SubscriptionTrialController],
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
  private readonly trial = inject(SubscriptionTrialController);
  private readonly plansApi = inject(BillingPlansService);
  private readonly context = inject(ShopContextService);
  private readonly locale = inject(LocalizationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly selectedAccount = input<BillingAccount | null>(null);
  readonly shopLinked = input(false);
  readonly linkingPending = input(false);
  readonly shopStatus = input<ShopSubscriptionStatus | null>(null);
  readonly isShopOwner = input(false);
  readonly activeShopName = input('');
  readonly refreshTick = input(0);

  readonly activated = output<void>();
  readonly goToStep = output<'account' | 'permission'>();

  protected readonly trialPreview = this.trial.preview;
  protected readonly trialDraft = this.trial.draft;
  protected readonly trialOperation = this.trial.operation;
  protected readonly trialChecked = this.trial.checked;
  protected readonly trialBusy = this.trial.busy;
  protected readonly trialError = this.trial.error;

  protected readonly plans = signal<readonly PublishedPlan[]>([]);
  protected readonly plansLoading = signal(false);
  protected readonly plansUnavailable = signal(false);
  protected readonly cycle = signal<'Month' | 'Year'>('Month');

  protected readonly awaitingLink = computed(() => this.linkingPending() && !this.shopLinked());
  protected readonly setupComplete = computed(
    () => !!this.selectedAccount() && (this.shopLinked() || this.linkingPending()),
  );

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

  protected readonly trialStaffKey = computed(() =>
    this.trialPreview()?.policy?.memberCap === 1
      ? 'billing.hub.plans.oneStaff'
      : 'billing.hub.plans.upToStaff',
  );

  protected readonly planStaffKeyById = computed<Readonly<Record<string, string>>>(() => {
    const keys: Record<string, string> = {};
    for (const plan of this.plans()) {
      keys[plan.planId] =
        plan.membersPerShop === 1
          ? 'billing.hub.plans.oneStaffPerShop'
          : 'billing.hub.plans.staffPerShop';
    }
    return keys;
  });

  private readonly trialLoadKey = computed<string | null>(() => {
    const scope = this.context.scope();
    if (!this.showTrialSection() || !scope?.shopId) {
      return null;
    }
    if (this.awaitingLink()) {
      return 'awaiting-link';
    }
    const accountId = (this.shopStatus()?.accountId ?? '').toLowerCase();
    return `${scope.userId}|${scope.shopId}|${scope.epoch}|${this.shopLinked() ? '1' : '0'}|${accountId}|${this.refreshTick()}`;
  });

  constructor() {
    this.trial.registerActivationCallback(() => this.activated.emit());

    effect((cleanup) => {
      const key = this.trialLoadKey();
      const scope = untracked(() => this.context.scope());
      untracked(() => {
        if (key === 'awaiting-link' || !key || !scope?.shopId) {
          this.trial.clear();
        } else {
          this.trial.load(scope);
        }
      });
      cleanup(() => this.trial.cancelPending());
    });

    effect(() => {
      if (this.refreshTick() > 0) {
        untracked(() => this.loadPlans());
      }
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
    this.trial.confirm();
  }

  protected retryTrial(): void {
    this.trial.retry();
  }

  protected reloadTrial(): void {
    this.trial.reload();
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
