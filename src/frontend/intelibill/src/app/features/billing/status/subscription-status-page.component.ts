import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
  ZonedInstantComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowLeft, LucideRefreshCw } from '@lucide/angular';
import { type Subscription, map } from 'rxjs';
import { CapacityChangePreviewComponent } from '../changes/capacity-change-preview.component';
import { CapacityReductionPreviewComponent } from '../changes/capacity-reduction-preview.component';
import { OwnerReopeningComponent } from '../closure/owner-reopening.component';
import { AccountClosureComponent } from '../closure/account-closure.component';
import { ClosureConfirmationComponent } from '../closure/closure-confirmation.component';
import { AuthService } from '../../../core/auth/auth.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import {
  BILLING_TIME_ZONE,
  formatBillingInstant,
  isShopTradingAuthority,
  type AccountTermStatus,
  type ShopSubscriptionStatus,
  type ShopTradingAuthority,
  type StatusFailure,
  type SubscriptionTermStatus,
  type TradingAuthorityFailure,
} from './subscription-status.models';
import { SubscriptionCancellationComponent } from '../subscriptions/subscription-cancellation.component';
import { SubscriptionCancellationWithdrawalComponent } from '../subscriptions/subscription-cancellation-withdrawal.component';
import { EntitlementSynchronizationComponent } from './entitlement-synchronization.component';
import { LicenseNoticeComponent } from './license-notice.component';
import { watchBillingChanges } from '../services/billing-realtime.service';
import { StatusReadError, SubscriptionStatusService, TradingAuthorityReadError } from './subscription-status.service';

type StatusView =
  | { readonly kind: 'loading' | 'noShop' }
  | { readonly kind: 'failed'; readonly failure: StatusFailure }
  | { readonly kind: 'shop'; readonly status: ShopSubscriptionStatus }
  | {
      readonly kind: 'account';
      readonly evaluatedAt: string;
      readonly items: readonly AccountTermStatus[];
      readonly observeOnly: boolean;
    };

type TradingAuthorityView =
  | { readonly kind: 'loading' }
  | { readonly kind: 'verified'; readonly authority: ShopTradingAuthority }
  | { readonly kind: 'failed'; readonly failure: TradingAuthorityFailure };

/**
 * Read-only access status for the active shop or, for billing members, one account. Values are rendered
 * exactly as licensing evaluated them, in IST; nothing is computed here. A change of person or shop, or a
 * failed verification, clears the previous status, and a late answer from an earlier scope is discarded.
 */
@Component({
  selector: 'app-subscription-status-page',
  standalone: true,
  imports: [
    NgTemplateOutlet,
    RouterLink,
    TranslocoPipe,
    LocaleMoneyPipe,
    PageSkeletonComponent,
    EntitlementSynchronizationComponent,
    LicenseNoticeComponent,
    SubscriptionCancellationComponent,
    SubscriptionCancellationWithdrawalComponent,
    ClosureConfirmationComponent,
    AccountClosureComponent,
    OwnerReopeningComponent,
    CapacityChangePreviewComponent,
    CapacityReductionPreviewComponent,
    ZonedInstantComponent,
    IbButtonDirective,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowLeft,
    LucideRefreshCw,
  ],
  templateUrl: './subscription-status-page.component.html',
  styleUrls: ['../_billing-shared.scss', './subscription-status-page.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class SubscriptionStatusPageComponent {
  private readonly api = inject(SubscriptionStatusService);
  private readonly auth = inject(AuthService);
  private readonly localization = inject(LocalizationService);
  private readonly route = inject(ActivatedRoute);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly accountId = toSignal(
    this.route.paramMap.pipe(map((params) => params.get('accountId')?.toLowerCase() ?? null)),
    { initialValue: this.route.snapshot.paramMap.get('accountId')?.toLowerCase() ?? null },
  );
  protected readonly isShopOwner = computed(() => {
    const session = this.auth.session();
    return !!session?.activeShopId && session.shops?.some((shop) => shop.shopId === session.activeShopId && shop.role === 'Owner');
  });
  private readonly scope = computed(() => {
    const session = this.auth.session();
    return session ? `${session.user.id}|${session.activeShopId ?? ''}` : '';
  });
  protected readonly language = this.localization.currentLanguage;
  protected readonly zone = BILLING_TIME_ZONE;
  protected readonly view = signal<StatusView>({ kind: 'loading' });
  protected readonly trading = signal<TradingAuthorityView | null>(null);
  protected readonly showObserveOnlyBanner = computed(() => {
    const current = this.view();
    if (current.kind === 'shop') {
      return current.status.observeOnly && !current.status.closedAt;
    }
    return current.kind === 'account' && current.observeOnly;
  });
  protected readonly enforcedBannerKey = computed(() => {
    const current = this.view();
    if (current.kind === 'shop' && !current.status.observeOnly && !current.status.closedAt) {
      return 'billing.status.enforced';
    }
    if (current.kind === 'account' && !current.observeOnly) {
      return 'billing.status.enforcedAccount';
    }
    return null;
  });
  private request?: Subscription;
  private authorityRequest?: Subscription;
  private generation = 0;

  constructor() {
    effect(() => {
      this.scope();
      this.accountId();
      untracked(() => this.load());
    });
    watchBillingChanges(() => this.scope() ? this.accountId() ?? undefined : undefined, update => {
      if (update.account) this.load(true);
    });
    this.destroyRef.onDestroy(() => {
      this.request?.unsubscribe();
      this.authorityRequest?.unsubscribe();
    });
    this.shortcuts.registerMany(
      [
        {
          id: 'billing-status-refresh',
          keys: 'R',
          displayKeys: ['R'],
          label: this.transloco.translate('billing.status.refresh'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          run: () => this.load(),
        },
      ],
      this.destroyRef,
    );
  }

  protected load(keepCurrent = false) {
    this.request?.unsubscribe();
    this.authorityRequest?.unsubscribe();
    const generation = ++this.generation;
    if (!keepCurrent) {
      this.trading.set(null);
      this.view.set({ kind: 'loading' });
    }
    const settle = (view: StatusView) => generation === this.generation && this.view.set(view);
    const fail = (error: unknown) =>
      settle({ kind: 'failed', failure: error instanceof StatusReadError ? error.failure : 'unavailable' });
    const account = this.accountId();
    if (account) {
      this.trading.set(null);
      this.request = this.api
        .account(account)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (result) => settle({ kind: 'account', ...result }),
          error: fail,
        });
      return;
    }
    const shopId = this.auth.session()?.activeShopId;
    if (!shopId) {
      this.trading.set(null);
      this.view.set({ kind: 'noShop' });
      return;
    }
    this.loadTradingAuthority(shopId, generation, keepCurrent);
    this.request = this.api
      .shop(shopId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => settle(status.shopId === shopId ? { kind: 'shop', status } : { kind: 'failed', failure: 'unavailable' }),
        error: fail,
      });
  }

  private loadTradingAuthority(shopId: string, generation: number, keepCurrent = false) {
    if (!keepCurrent || !this.trading()) {
      this.trading.set({ kind: 'loading' });
    }
    const settle = (view: TradingAuthorityView) => generation === this.generation && this.trading.set(view);
    this.authorityRequest = this.api
      .tradingAuthority(shopId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (authority) =>
          settle(
            isShopTradingAuthority(authority, shopId)
              ? { kind: 'verified', authority }
              : { kind: 'failed', failure: 'unavailable' },
          ),
        error: (error: unknown) =>
          settle({
            kind: 'failed',
            failure: error instanceof TradingAuthorityReadError ? error.failure : 'unavailable',
          }),
      });
  }

  protected revalidate() {
    if ((this.request && !this.request.closed) || (this.authorityRequest && !this.authorityRequest.closed)) {
      return;
    }
    if (document.visibilityState === 'visible') {
      this.load(true);
    }
  }

  protected instant(value: string | null, exact = false) {
    return formatBillingInstant(value, this.localization.currentLanguage(), exact);
  }

  /** Trial and courtesy deadlines are exact instants (not calendar boundaries), shown to the recorded second. */
  protected exact(term: SubscriptionTermStatus) {
    return term.basis === 'Trial' || term.basis === 'Complimentary';
  }

  /** A courtesy grant has an access end, never a paid-through date. */
  protected endLabel(term: SubscriptionTermStatus) {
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

  protected rupees(paise: number | null) {
    return paise === null ? null : paise / 100;
  }
}
