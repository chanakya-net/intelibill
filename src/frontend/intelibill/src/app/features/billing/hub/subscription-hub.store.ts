import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { IbTagTone } from '@intelibill/ui';
import { Subscription } from 'rxjs';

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
import type { HubTradingAuthorityView } from './subscription-status-step.component';

export type HubTab = 'account' | 'permission' | 'plans' | 'status';

const VALID_TABS = new Set<HubTab>(['account', 'permission', 'plans', 'status']);

export function parseHubTab(raw: string | null | undefined): HubTab | null {
  return raw && VALID_TABS.has(raw as HubTab) ? (raw as HubTab) : null;
}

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

  private userPickedTab = false;
  private accountsSettled = false;
  private statusSettled = false;
  private accountsGeneration = 0;
  private statusGeneration = 0;
  private accountsSub?: Subscription;
  private statusSub?: Subscription;
  private authoritySub?: Subscription;

  private readonly ownerUserId = computed(() => this.auth.session()?.user.id ?? null);
  readonly activeShopId = computed(() => this.auth.session()?.activeShopId ?? null);
  readonly activeShopName = computed(() => {
    const session = this.auth.session();
    const shop = session?.shops?.find((row) => row.shopId === session.activeShopId);
    return shop?.shopName ?? '';
  });

  readonly isShopOwner = computed(() => {
    const session = this.auth.session();
    return (
      !!session?.activeShopId &&
      !!session.shops?.some((shop) => shop.shopId === session.activeShopId && shop.role === 'Owner')
    );
  });

  /** Only owners (or users without an active shop) see and query commercial billing accounts. */
  readonly showGuidedSteps = computed(() => !this.activeShopId() || this.isShopOwner());

  readonly accounts = computed(() =>
    this.listedAccounts().filter(
      (account) => !this.authority.state(this.ownerUserId() ?? '', account.accountId).denied,
    ),
  );

  readonly selectedAccount = computed<BillingAccount | null>(() => {
    const list = this.accounts();
    if (list.length === 0) {
      return null;
    }
    const explicit = this.explicitAccountId();
    if (explicit) {
      const match = list.find((item) => item.accountId === explicit);
      if (match) {
        return match;
      }
    }
    const linkedId = this.shopStatus()?.accountId?.toLowerCase();
    if (linkedId) {
      const linked = list.find((item) => item.accountId.toLowerCase() === linkedId);
      if (linked) {
        return linked;
      }
    }
    return list[0];
  });

  readonly step1Done = computed(() => this.accounts().length > 0);
  readonly step2Done = computed(() => {
    const status = this.shopStatus();
    if (!status?.accountId) {
      return false;
    }
    const selected = this.selectedAccount();
    return !selected || status.accountId.toLowerCase() === selected.accountId.toLowerCase();
  });
  readonly step3Done = computed(() => {
    const status = this.shopStatus();
    return !!status?.term && (status.state === 'Active' || status.state === 'Grace' || status.state === 'Scheduled');
  });

  readonly headerPillTone = computed<IbTagTone>(() => {
    const state = this.shopStatus()?.state;
    if (!state || state === 'PendingActivation' || state === 'Grace') {
      return 'warn';
    }
    if (state === 'Active' || state === 'Scheduled') {
      return 'success';
    }
    return 'danger';
  });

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

    this.destroyRef.onDestroy(() => {
      this.accountsSub?.unsubscribe();
      this.statusSub?.unsubscribe();
      this.authoritySub?.unsubscribe();
    });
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
    if (this.showGuidedSteps()) {
      this.loadAccounts();
    }
    if (this.activeShopId()) {
      this.loadShopStatus();
    }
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
    this.accountsSub?.unsubscribe();
    this.statusSub?.unsubscribe();
    this.authoritySub?.unsubscribe();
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
          if (generation !== this.statusGeneration || this.activeShopId() !== shopId) {
            return;
          }
          if (status.shopId !== shopId) {
            this.statusError.set('unavailable');
          } else {
            this.shopStatus.set(status);
            this.statusError.set(null);
            this.cue.syncFromStatus(status);
          }
          this.statusLoading.set(false);
          this.statusSettled = true;
          this.chooseInitialTabIfNeeded();
        },
        error: (error: unknown) => {
          if (generation !== this.statusGeneration || this.activeShopId() !== shopId) {
            return;
          }
          this.statusError.set(error instanceof StatusReadError ? error.failure : 'unavailable');
          this.statusLoading.set(false);
          this.statusSettled = true;
        },
      });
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
          if (generation !== this.statusGeneration || this.activeShopId() !== shopId) {
            return;
          }
          this.tradingAuthority.set(
            isShopTradingAuthority(authority, shopId)
              ? { kind: 'verified', authority }
              : { kind: 'failed', failure: 'unavailable' },
          );
        },
        error: (error: unknown) => {
          if (generation !== this.statusGeneration || this.activeShopId() !== shopId) {
            return;
          }
          this.tradingAuthority.set({
            kind: 'failed',
            failure: error instanceof TradingAuthorityReadError ? error.failure : 'unavailable',
          });
        },
      });
  }

  private chooseInitialTabIfNeeded(): void {
    if (this.userPickedTab || !this.showGuidedSteps() || !this.accountsSettled || !this.statusSettled) {
      return;
    }
    if (!this.activeShopId()) {
      this.activeTab.set('account');
      return;
    }
    if (this.step3Done()) {
      this.activeTab.set('status');
    } else if (!this.step1Done()) {
      this.activeTab.set('account');
    } else if (!this.step2Done()) {
      this.activeTab.set('permission');
    } else {
      this.activeTab.set('plans');
    }
  }
}
