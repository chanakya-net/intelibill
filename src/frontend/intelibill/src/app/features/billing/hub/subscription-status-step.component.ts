import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbTagComponent, type IbTagTone, ZonedInstantComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideArrowRight,
  LucideCreditCard,
  LucideReceipt,
  LucideRefreshCw,
  LucideShare2,
  LucideShieldCheck,
  LucideUsers,
} from '@lucide/angular';

import { LocalizationService } from '../../../core/i18n/localization.service';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { ClosureConfirmationComponent } from '../closure/closure-confirmation.component';
import { OwnerReopeningComponent } from '../closure/owner-reopening.component';
import type { BillingAccount } from '../services/billing-account.models';
import { EntitlementSynchronizationComponent } from '../status/entitlement-synchronization.component';
import {
  BILLING_TIME_ZONE,
  formatBillingInstant,
  type ShopSubscriptionStatus,
  type ShopTradingAuthority,
  type StatusFailure,
  type SubscriptionTermStatus,
  type TradingAuthorityFailure,
} from '../status/subscription-status.models';
import {
  computeRemainingDays,
  computeTermProgressPercent,
  formatFriendlyBillingDate,
  formatShortBillingDate,
} from './subscription-date.util';

export interface TimelineEntry {
  readonly tone: 'good' | 'action' | 'warn' | 'neutral';
  readonly whenKey: string;
  readonly textKey: string;
  readonly params?: Readonly<Record<string, string>>;
}

export type HubTradingAuthorityView =
  | { readonly kind: 'loading' }
  | { readonly kind: 'verified'; readonly authority: ShopTradingAuthority }
  | { readonly kind: 'failed'; readonly failure: TradingAuthorityFailure };

@Component({
  selector: 'app-subscription-status-step',
  standalone: true,
  imports: [
    RouterLink,
    TranslocoPipe,
    LocaleMoneyPipe,
    PageSkeletonComponent,
    IbButtonDirective,
    IbTagComponent,
    ZonedInstantComponent,
    EntitlementSynchronizationComponent,
    ClosureConfirmationComponent,
    OwnerReopeningComponent,
    LucideArrowRight,
    LucideCreditCard,
    LucideReceipt,
    LucideRefreshCw,
    LucideShare2,
    LucideShieldCheck,
    LucideUsers,
  ],
  templateUrl: './subscription-status-step.component.html',
  styleUrls: ['../_billing-shared.scss', './_subscription-hub.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubscriptionStatusStepComponent {
  private readonly localization = inject(LocalizationService);

  readonly shopStatus = input<ShopSubscriptionStatus | null>(null);
  readonly tradingAuthority = input<HubTradingAuthorityView | null>(null);
  readonly statusLoading = input(false);
  readonly statusError = input<StatusFailure | null>(null);
  readonly noShop = input(false);
  readonly selectedAccount = input<BillingAccount | null>(null);
  readonly isShopOwner = input(false);
  readonly activeShopName = input('');

  readonly reloadRequested = output<void>();
  readonly goToStep = output<'account' | 'permission' | 'plans'>();

  protected readonly language = this.localization.currentLanguage;
  protected readonly zone = BILLING_TIME_ZONE;

  protected readonly term = computed(() => this.shopStatus()?.term ?? null);
  protected readonly enforcementTone = computed<IbTagTone>(() =>
    this.shopStatus()?.observeOnly === false ? 'success' : 'info',
  );
  protected readonly enforcementLabelKey = computed(() =>
    this.shopStatus()?.observeOnly === false
      ? 'billing.status.enforcement.enforced'
      : 'billing.status.enforcement.observeOnly',
  );

  protected readonly memberAllowanceKey = computed(() => {
    const allowance = this.term()?.memberAllowance ?? null;
    if (allowance === null) {
      return 'billing.status.notRecorded';
    }
    return allowance === 1 ? 'billing.hub.plans.oneStaff' : 'billing.hub.plans.upToStaff';
  });

  protected readonly remainingDays = computed(() => {
    const status = this.shopStatus();
    const term = status?.term;
    if (!status || !term) {
      return null;
    }
    return computeRemainingDays(term.paidThrough, status.evaluatedAt);
  });

  protected readonly progressPercent = computed(() => {
    const status = this.shopStatus();
    const term = status?.term;
    if (!status || !term) {
      return null;
    }
    return computeTermProgressPercent(term.startsAt, term.paidThrough, status.evaluatedAt);
  });

  protected readonly friendlyEndDate = computed(() =>
    formatFriendlyBillingDate(this.term()?.paidThrough, this.language()),
  );

  protected readonly friendlyGraceDate = computed(() =>
    formatFriendlyBillingDate(this.term()?.graceEndsAt, this.language()),
  );

  protected readonly shortEndDate = computed(() =>
    formatShortBillingDate(this.term()?.paidThrough, this.language()),
  );

  protected readonly shortGraceDate = computed(() =>
    formatShortBillingDate(this.term()?.graceEndsAt, this.language()),
  );

  protected readonly timelineEntries = computed((): readonly TimelineEntry[] => {
    const status = this.shopStatus();
    if (!status || status.closedAt || status.enforcedSuspensionMode) {
      return [];
    }
    const term = status.term;
    const shortEnd = this.shortEndDate() ?? '';
    const shortGrace = this.shortGraceDate() ?? '';

    if (!term || status.state === 'PendingActivation') {
      return this.pendingTimeline();
    }
    if (status.state === 'Expired') {
      return this.expiredTimeline(shortEnd);
    }
    if (status.state === 'Grace') {
      return this.graceTimeline(shortGrace, shortEnd);
    }
    if (term.basis === 'Trial') {
      return [
        { tone: 'good', whenKey: 'billing.hub.timeline.today', textKey: 'billing.hub.timeline.activeToday' },
        {
          tone: 'action',
          whenKey: 'billing.hub.timeline.byDate',
          textKey: 'billing.hub.timeline.trialByDate',
          params: { date: shortEnd },
        },
        {
          tone: 'neutral',
          whenKey: 'billing.hub.timeline.afterDate',
          textKey: 'billing.hub.timeline.trialAfterDate',
          params: { date: shortEnd },
        },
      ];
    }
    if (term.basis === 'Complimentary') {
      return [
        { tone: 'good', whenKey: 'billing.hub.timeline.today', textKey: 'billing.hub.timeline.activeToday' },
        {
          tone: 'action',
          whenKey: 'billing.hub.timeline.byDate',
          textKey: 'billing.hub.timeline.courtesyByDate',
          params: { date: shortEnd },
        },
        {
          tone: 'neutral',
          whenKey: 'billing.hub.timeline.afterDate',
          textKey: 'billing.hub.timeline.courtesyAfterDate',
          params: { date: shortEnd },
        },
      ];
    }
    if (term.cancellation) {
      return [
        { tone: 'good', whenKey: 'billing.hub.timeline.today', textKey: 'billing.hub.timeline.activeToday' },
        {
          tone: 'action',
          whenKey: 'billing.hub.timeline.byDate',
          textKey: 'billing.hub.timeline.cancelledByDate',
          params: { date: shortEnd },
        },
        {
          tone: 'neutral',
          whenKey: 'billing.hub.timeline.afterDate',
          textKey: 'billing.hub.timeline.cancelledAfterDate',
          params: { date: shortEnd },
        },
      ];
    }
    return [
      { tone: 'good', whenKey: 'billing.hub.timeline.today', textKey: 'billing.hub.timeline.activeToday' },
      { tone: 'action', whenKey: 'billing.hub.timeline.byDate', textKey: 'billing.hub.timeline.paidByDate', params: { date: shortEnd } },
      {
        tone: 'neutral',
        whenKey: 'billing.hub.timeline.afterDate',
        textKey: shortGrace ? 'billing.hub.timeline.paidAfterWithGrace' : 'billing.hub.timeline.paidAfterNoGrace',
        params: { date: shortEnd, graceDate: shortGrace },
      },
    ];
  });

  private pendingTimeline(): TimelineEntry[] {
    return [
      { tone: 'warn', whenKey: 'billing.hub.timeline.today', textKey: 'billing.hub.timeline.pendingToday' },
      {
        tone: 'action',
        whenKey: 'billing.hub.timeline.nextStep',
        textKey: this.isShopOwner() ? 'billing.hub.timeline.pendingNextOwner' : 'billing.hub.timeline.pendingNextMember',
      },
      { tone: 'good', whenKey: 'billing.hub.timeline.whatWorksNow', textKey: 'billing.hub.timeline.pendingWhatWorks' },
    ];
  }

  private expiredTimeline(shortEnd: string): TimelineEntry[] {
    return [
      { tone: 'warn', whenKey: 'billing.hub.timeline.today', textKey: 'billing.hub.timeline.expiredToday', params: { date: shortEnd } },
      { tone: 'good', whenKey: 'billing.hub.timeline.whatStillWorks', textKey: 'billing.hub.timeline.expiredWhatWorks' },
      {
        tone: 'action',
        whenKey: 'billing.hub.timeline.nextStep',
        textKey: this.isShopOwner() ? 'billing.hub.timeline.expiredNextOwner' : 'billing.hub.timeline.expiredNextMember',
      },
    ];
  }

  protected readonly summaryHeadlineKey = computed(() => {
    const status = this.shopStatus();
    const term = status?.term;
    if (!status || !term) {
      return 'billing.hub.status.noPlanHeading';
    }
    if (status.state === 'Expired') {
      return 'billing.hub.status.expiredHeading';
    }
    if (status.state === 'Grace') {
      return 'billing.hub.status.graceHeading';
    }
    if (status.state === 'Suspended') {
      return 'billing.hub.status.suspendedHeading';
    }
    if (term.basis === 'Trial') {
      return 'billing.hub.status.trialHeading';
    }
    if (term.basis === 'Complimentary') {
      return 'billing.hub.status.complimentaryHeading';
    }
    return 'billing.hub.status.paidHeading';
  });

  private graceTimeline(shortGrace: string, shortEnd: string): readonly TimelineEntry[] {
    return [
      {
        tone: 'warn',
        whenKey: 'billing.hub.timeline.today',
        textKey: 'billing.hub.timeline.graceToday',
        params: { date: shortGrace || shortEnd },
      },
      {
        tone: 'action',
        whenKey: 'billing.hub.timeline.byDate',
        textKey: 'billing.hub.timeline.graceByDate',
        params: { date: shortGrace || shortEnd },
      },
      {
        tone: 'neutral',
        whenKey: 'billing.hub.timeline.afterDate',
        textKey: 'billing.hub.timeline.graceAfterDate',
        params: { date: shortGrace || shortEnd },
      },
    ];
  }

  protected instant(value: string | null | undefined, exact = false): string | null {
    return formatBillingInstant(value ?? null, this.language(), exact);
  }

  protected exact(term: SubscriptionTermStatus): boolean {
    return term.basis === 'Trial' || term.basis === 'Complimentary';
  }

  protected endLabel(term: SubscriptionTermStatus): string {
    return term.basis === 'Trial'
      ? 'billing.trial.deadline'
      : term.basis === 'Complimentary'
        ? 'billing.status.courtesyEnds'
        : 'billing.status.paidThrough';
  }

  protected stateTone(state: string): IbTagTone {
    const normalized = state.toLowerCase();
    if (normalized.includes('active') || normalized.includes('trial')) {
      return 'success';
    }
    if (normalized.includes('grace') || normalized.includes('pending')) {
      return 'warn';
    }
    if (
      normalized.includes('suspend') ||
      normalized.includes('expired') ||
      normalized.includes('closed') ||
      normalized.includes('blocked')
    ) {
      return 'danger';
    }
    return 'neutral';
  }

  protected rupees(paise: number | null): number | null {
    return paise === null ? null : paise / 100;
  }
}
