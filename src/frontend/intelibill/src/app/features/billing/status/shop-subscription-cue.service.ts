import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { Subscription } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ShopUpdatesSignalRService } from '../../../core/services/shop-updates-signalr.service';
import type { ShopSubscriptionStatus } from './subscription-status.models';
import { SubscriptionStatusService } from './subscription-status.service';

export type SubscriptionCueKind = 'none' | 'inactive' | 'expired';

/**
 * Tracks whether the active shop lacks an active trial or paid subscription so the shell
 * can render a calm top ribbon and sidebar dot. Uses only the operational shop-status endpoint
 * (never commercial billing endpoints) and stays silent on verification outages.
 */
@Injectable({ providedIn: 'root' })
export class ShopSubscriptionCueService {
  private readonly auth = inject(AuthService);
  private readonly context = inject(ShopContextService);
  private readonly statusApi = inject(SubscriptionStatusService);
  private readonly updates = inject(ShopUpdatesSignalRService);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  private readonly shopStatus = signal<ShopSubscriptionStatus | null>(null);
  private pending?: Subscription;
  private generation = 0;

  private readonly targetKey = computed(() => {
    const session = this.auth.session();
    if (!session?.activeShopId || this.context.transitioning() || this.context.dataRestricted()) {
      return null;
    }
    return `${session.user.id}|${session.activeShopId}`;
  });

  readonly status = this.shopStatus.asReadonly();

  readonly cueKind = computed<SubscriptionCueKind>(() => {
    const current = this.shopStatus();
    if (!current || current.closedAt || current.enforcedSuspensionMode) {
      return 'none';
    }
    if (current.state === 'Expired') {
      return 'expired';
    }
    if (current.state === 'PendingActivation' || (!current.term && current.state !== 'Suspended')) {
      return 'inactive';
    }
    return 'none';
  });

  readonly needsAttention = computed(() => this.cueKind() !== 'none');

  constructor() {
    effect(() => {
      const key = this.targetKey();
      untracked(() => this.resetAndLoad(key));
    });

    this.updates.authorityChanged$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refresh());

    this.destroyRef.onDestroy(() => {
      this.generation++;
      this.pending?.unsubscribe();
    });
  }

  /** Allows the unified subscription page to push fresh shop status directly without an extra wait. */
  syncFromStatus(status: ShopSubscriptionStatus | null): void {
    const activeShopId = this.auth.session()?.activeShopId;
    if (!status || !activeShopId || status.shopId !== activeShopId) {
      return;
    }
    this.shopStatus.set(status);
  }

  refresh(): void {
    const key = this.targetKey();
    if (!key || this.document.visibilityState === 'hidden') {
      return;
    }
    this.load(key);
  }

  private resetAndLoad(key: string | null): void {
    this.generation++;
    this.pending?.unsubscribe();
    this.shopStatus.set(null);
    if (!key) {
      return;
    }
    this.load(key);
  }

  private load(key: string): void {
    const shopId = this.auth.session()?.activeShopId;
    if (!shopId) {
      return;
    }
    this.pending?.unsubscribe();
    const generation = ++this.generation;
    this.pending = this.statusApi
      .shop(shopId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          if (generation !== this.generation || this.targetKey() !== key || result.shopId !== shopId) {
            return;
          }
          this.shopStatus.set(result);
        },
        error: () => {
          // Verification outages must never masquerade as an inactive subscription.
          if (generation === this.generation && this.targetKey() === key) {
            this.shopStatus.set(null);
          }
        },
      });
  }
}
