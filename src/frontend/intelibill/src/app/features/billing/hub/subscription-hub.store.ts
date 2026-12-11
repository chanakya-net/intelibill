import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { IbTagTone } from '@intelibill/ui';
import type { Subscription } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import type { BillingAccount } from '../services/billing-account.models';
import { BillingAccountService } from '../services/billing-account.service';
import { watchBillingChanges } from '../services/billing-realtime.service';
import { ShopSubscriptionCueService } from '../status/shop-subscription-cue.service';
import {
  isShopTradingAuthority,
  type ShopSubscriptionStatus,
  type StatusFailure,
} from '../status/subscription-status.models';
import {
  StatusReadError,
  SubscriptionStatusService,
  TradingAuthorityReadError,
} from '../status/subscription-status.service';
import {
  chooseInitialHubTab,
  hasActiveSubscriptionTerm,
  type HubTab,
  isSessionShopOwner,
  isShopLinkedToAccount,
  parseHubTab,
  resolveActiveShopName,
  resolveHeaderPillTone,
  resolveSelectedBillingAccount,
} from './subscription-hub.util';
import type { HubTradingAuthorityView } from './subscription-status-step.component';

export { type HubTab, parseHubTab };

const SHOP_LINK_POLL_INTERVAL_MS = 1000;
const SHOP_LINK_MAX_POLLS = 10;

@Injectable()
export class SubscriptionHubStore {
  private readonly auth = inject(AuthService);
  private readonly billingApi = inject(BillingAccountService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly statusApi = inject(SubscriptionStatusService);
  private readonly cue = inject(ShopSubscriptionCueService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly listedAccounts = signal<readonly BillingAccount[]>([]);
  private readonly explicitAccountId = signal<string | null>(null);
  private readonly requestedTab = signal<HubTab | null>(null);

  readonly accountsLoading = signal(false);
  readonly accountsLoadFailed = signal(false);
  readonly shopStatus = signal<ShopSubscriptionStatus | null>(null);
  readonly statusLoading = signal(false);
  readonly statusError = signal<StatusFailure | null>(null);
  readonly tradingAuthority = signal<HubTradingAuthorityView | null>(null);
  readonly activeTab = signal<HubTab>('status');
  readonly linkingPending = signal(false);
  readonly refreshTick = signal(0);

  private userPickedTab = false;
  private accountsSettled = false;
  private statusSettled = false;
  private accountsGeneration = 0;
  private statusGeneration = 0;
  private linkPollAttempts = 0;
  private linkPollTimer?: ReturnType<typeof setTimeout>;
  private accountsSub?: Subscription;
  private statusSub?: Subscription;
  private authoritySub?: Subscription;

  private readonly ownerUserId = computed(() => this.auth.session()?.user.id ?? null);
  readonly activeShopId = computed(() => this.auth.session()?.activeShopId ?? null);
  readonly activeShopName = computed(() => resolveActiveShopName(this.auth.session()));
  readonly isShopOwner = computed(() => isSessionShopOwner(this.auth.session()));
  /** Only owners (or users without an active shop) see and query commercial billing accounts. */
  readonly showGuidedSteps = computed(() => !this.activeShopId() || this.isShopOwner());

  readonly accounts = computed(() =>
    this.listedAccounts().filter(
      (account) => !this.authority.state(this.ownerUserId() ?? '', account.accountId).denied,
    ),
  );

  readonly selectedAccount = computed<BillingAccount | null>(() =>
    resolveSelectedBillingAccount(this.accounts(), this.explicitAccountId(), this.shopStatus()?.accountId),
  );
  readonly step1Done = computed(() => this.accounts().length > 0);
  readonly step2Done = computed(() => isShopLinkedToAccount(this.shopStatus(), this.selectedAccount()));
  readonly step3Done = computed(() => hasActiveSubscriptionTerm(this.shopStatus()));
  readonly headerPillTone = computed<IbTagTone>(() => resolveHeaderPillTone(this.shopStatus()));

  private readonly scopeKey = computed(() => {
    const session = this.auth.session();
    return session ? `${session.user.id}|${session.activeShopId ?? ''}|${this.showGuidedSteps()}` : '';
  });

  constructor() {
    effect(() => {
      this.scopeKey();
      untracked(() => this.resetForScope());
    });

    watchBillingChanges(
      () => (this.showGuidedSteps() && this.ownerUserId() ? this.selectedAccount()?.accountId ?? null : undefined),
      (update) => {
        if (update.memberships) {
          this.loadAccounts(true);
        }
        if (update.account) {
          this.loadShopStatus(true);
        }
      },
      { blocked: () => this.accountsLoading() || this.statusLoading() },
    );

    this.destroyRef.onDestroy(() => this.cancelActiveReads());
  }

  private cancelActiveReads(): void {
    this.stopLinkPolling();
    this.accountsSub?.unsubscribe();
    this.statusSub?.unsubscribe();
    this.authoritySub?.unsubscribe();
  }

  applyRequestedTab(tab: HubTab | null): void {
    this.requestedTab.set(tab);
    if (tab && (this.showGuidedSteps() || tab === 'status')) {
      this.userPickedTab = true;
      this.activeTab.set(tab);
    }
  }

  selectTab(tab: HubTab): boolean {
    if (!this.showGuidedSteps() && tab !== 'status') {
      return false;
    }
    this.userPickedTab = true;
    this.activeTab.set(tab);
    return true;
  }

  selectAccount(accountId: string): void {
    this.explicitAccountId.set(accountId);
  }

  recordCreatedAccount(account: BillingAccount): void {
    this.listedAccounts.update((list) =>
      list.some((item) => item.accountId === account.accountId) ? list : [...list, account],
    );
    this.explicitAccountId.set(account.accountId);
    this.loadAccounts(true);
  }

  reloadAll(): void {
    this.refreshTick.update((tick) => tick + 1);
    this.reloadAccounts();
    this.reloadStatus();
  }

  reloadAccounts(background = false): void {
    if (this.showGuidedSteps()) {
      this.loadAccounts(background);
    }
  }

  reloadStatus(background = false): void {
    if (this.activeShopId()) {
      this.loadShopStatus(background);
    }
  }

  awaitShopLink(): void {
    if (!this.activeShopId() || this.step2Done()) {
      this.stopLinkPolling();
      this.reloadStatus(true);
      return;
    }
    this.linkingPending.set(true);
    this.linkPollAttempts = 0;
    this.loadShopStatus(true);
  }

  revalidate(): void {
    if (document.visibilityState !== 'visible') {
      return;
    }
    if (this.showGuidedSteps() && !this.accountsLoading()) {
      this.loadAccounts(true);
    }
    if (this.activeShopId() && !this.statusLoading()) {
      this.loadShopStatus(true);
    }
  }

  private resetForScope(): void {
    this.cancelActiveReads();
    this.listedAccounts.set([]);
    this.explicitAccountId.set(null);
    this.accountsLoadFailed.set(false);
    this.shopStatus.set(null);
    this.statusError.set(null);
    this.tradingAuthority.set(null);
    this.accountsSettled = !this.showGuidedSteps();
    this.statusSettled = !this.activeShopId();

    const requested = this.requestedTab();
    if (requested && (this.showGuidedSteps() || requested === 'status')) {
      this.userPickedTab = true;
      this.activeTab.set(requested);
    } else {
      this.userPickedTab = false;
      this.activeTab.set(this.showGuidedSteps() && !this.activeShopId() ? 'account' : 'status');
    }

    if (this.showGuidedSteps() && this.ownerUserId()) {
      this.loadAccounts();
    }
    if (this.activeShopId()) {
      this.loadShopStatus();
    }
  }

  private loadAccounts(background = false): void {
    const user = this.ownerUserId();
    if (!user) {
      return;
    }
    this.accountsSub?.unsubscribe();
    const generation = ++this.accountsGeneration;
    if (!background) {
      this.accountsLoading.set(true);
    }
    this.accountsLoadFailed.set(false);
    this.accountsSub = this.billingApi
      .list()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (accounts) => {
          if (generation !== this.accountsGeneration || user !== this.ownerUserId()) {
            return;
          }
          this.listedAccounts.set(accounts);
          this.accountsLoading.set(false);
          this.accountsSettled = true;
          this.chooseInitialTabIfNeeded();
        },
        error: (failure: unknown) => {
          if (generation !== this.accountsGeneration || user !== this.ownerUserId()) {
            return;
          }
          if (failure instanceof HttpErrorResponse && (failure.status === 401 || failure.status === 403)) {
            this.listedAccounts.set([]);
          }
          this.accountsLoadFailed.set(true);
          this.accountsLoading.set(false);
          this.accountsSettled = true;
        },
      });
  }

  private isCurrentStatus(shopId: string, generation: number): boolean {
    return generation === this.statusGeneration && this.activeShopId() === shopId;
  }

  private loadShopStatus(keepCurrent = false): void {
    const shopId = this.activeShopId();
    if (!shopId) {
      return;
    }
    this.statusSub?.unsubscribe();
    this.authoritySub?.unsubscribe();
    const generation = ++this.statusGeneration;
    if (!keepCurrent && !this.shopStatus()) {
      this.statusLoading.set(true);
      this.statusError.set(null);
    }

    this.loadTradingAuthority(shopId, generation, keepCurrent);
    this.statusSub = this.statusApi
      .shop(shopId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => {
          if (!this.isCurrentStatus(shopId, generation)) {
            return;
          }
          if (status.shopId !== shopId) {
            this.statusError.set('unavailable');
          } else {
            this.shopStatus.set(status);
            this.statusError.set(null);
            this.cue.syncFromStatus(status);
          }
          this.finishStatusRead();
          this.chooseInitialTabIfNeeded();
        },
        error: (error: unknown) => {
          if (!this.isCurrentStatus(shopId, generation)) {
            return;
          }
          this.statusError.set(error instanceof StatusReadError ? error.failure : 'unavailable');
          this.finishStatusRead();
        },
      });
  }

  private finishStatusRead(): void {
    this.statusLoading.set(false);
    this.statusSettled = true;
    this.settleShopLinkPoll();
  }

  private loadTradingAuthority(shopId: string, generation: number, keepCurrent = false): void {
    if (!keepCurrent && !this.tradingAuthority()) {
      this.tradingAuthority.set({ kind: 'loading' });
    }
    this.authoritySub = this.statusApi
      .tradingAuthority(shopId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (authority) => {
          if (!this.isCurrentStatus(shopId, generation)) {
            return;
          }
          this.tradingAuthority.set(
            isShopTradingAuthority(authority, shopId)
              ? { kind: 'verified', authority }
              : { kind: 'failed', failure: 'unavailable' },
          );
        },
        error: (error: unknown) => {
          if (!this.isCurrentStatus(shopId, generation)) {
            return;
          }
          this.tradingAuthority.set({
            kind: 'failed',
            failure: error instanceof TradingAuthorityReadError ? error.failure : 'unavailable',
          });
        },
      });
  }

  private settleShopLinkPoll(): void {
    if (!this.linkingPending()) {
      return;
    }
    if (this.step2Done()) {
      this.stopLinkPolling();
    } else {
      this.scheduleLinkPoll();
    }
  }

  private scheduleLinkPoll(): void {
    clearTimeout(this.linkPollTimer);
    if (!this.linkingPending() || this.step2Done() || this.linkPollAttempts >= SHOP_LINK_MAX_POLLS) {
      this.stopLinkPolling();
      return;
    }
    this.linkPollTimer = setTimeout(() => {
      this.linkPollAttempts += 1;
      if (this.linkingPending() && !this.step2Done()) {
        this.loadShopStatus(true);
      } else {
        this.stopLinkPolling();
      }
    }, SHOP_LINK_POLL_INTERVAL_MS);
  }

  private stopLinkPolling(): void {
    clearTimeout(this.linkPollTimer);
    this.linkPollTimer = undefined;
    this.linkPollAttempts = 0;
    this.linkingPending.set(false);
  }

  private chooseInitialTabIfNeeded(): void {
    if (this.userPickedTab || !this.showGuidedSteps() || !this.accountsSettled || !this.statusSettled) {
      return;
    }
    this.activeTab.set(
      chooseInitialHubTab({
        activeShopId: this.activeShopId(),
        step1Done: this.step1Done(),
        step2Done: this.step2Done(),
        step3Done: this.step3Done(),
      }),
    );
  }
}
