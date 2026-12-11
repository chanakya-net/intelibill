import { HttpErrorResponse } from '@angular/common/http';
import type { DestroyRef, ElementRef, Injector } from '@angular/core';
import { computed, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { Subscription } from 'rxjs';
import { restoreTriggerFocus } from '../attention/attention-focus';
import type { AccountStatusApi } from './account-status-api.service';
import { type AccountStatus, type ProviderClosure } from './account-status-api.service';
import { statusRetryFocusSelectors } from './linked-attention-link';

export type AccountStatusOutcome = 'idle' | 'loading' | 'denied' | 'missing' | 'unavailable' | 'session';

/**
 * Coordinates generation-guarded reads of account status and operational closures for one page instance.
 */
export class AccountStatusReader {
  readonly status = signal<AccountStatus | null>(null);
  readonly closures = signal<readonly ProviderClosure[] | null>(null);
  readonly closureUnavailable = signal(false);
  readonly outcome = signal<AccountStatusOutcome>('idle');

  readonly trialShops = computed(
    () => this.status()?.items.filter((i) => i.status.basis === 'Trial').flatMap((i) => i.coveredShops) ?? [],
  );
  readonly accountShops = computed(() => [
    ...new Map(
      (this.status()?.items ?? []).flatMap((i) => i.coveredShops).map((s) => [s.shopId, s] as const),
    ).values(),
  ]);
  readonly accountEnforced = computed<boolean | null>(() => {
    const current = this.status();
    if (!current) {
      return null;
    }
    return current.observeOnly === false
      || current.items.some((i) => i.coveredShops.some((s) => !!s.synchronization?.enforcementActivatedAt));
  });

  private request?: Subscription;
  private closureRequest?: Subscription;
  private generation = 0;

  constructor(
    private readonly api: AccountStatusApi,
    private readonly destroyRef: DestroyRef,
    private readonly host: ElementRef<HTMLElement>,
    private readonly injector: Injector,
  ) {
    this.destroyRef.onDestroy(() => {
      this.request?.unsubscribe();
      this.closureRequest?.unsubscribe();
    });
  }

  get inFlight(): boolean {
    return !!this.request && !this.request.closed;
  }

  read(account: string, trigger?: HTMLElement, background = false): void {
    if (background) {
      this.request?.unsubscribe();
      this.closureRequest?.unsubscribe();
      this.generation++;
    } else {
      this.reset();
    }
    const generation = this.generation;
    if (!background) {
      this.outcome.set('loading');
    }
    this.closureRequest = this.api.closures(account).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (rows) => {
        if (generation === this.generation) {
          this.closures.set(rows);
        }
      },
      error: () => {
        if (generation === this.generation) {
          this.closures.set(null);
          this.closureUnavailable.set(true);
        }
      },
    });
    this.request = this.api.read(account).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (status) => {
        if (generation !== this.generation) {
          return;
        }
        this.status.set(status);
        this.outcome.set('idle');
        restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, statusRetryFocusSelectors);
      },
      error: (error: unknown) => {
        if (generation !== this.generation) {
          return;
        }
        this.status.set(null);
        const code = error instanceof HttpErrorResponse ? error.status : 0;
        const next: AccountStatusOutcome =
          code === 401 ? 'session' : code === 403 ? 'denied' : code === 404 ? 'missing' : 'unavailable';
        this.outcome.set(next);
        restoreTriggerFocus(this.host.nativeElement, this.injector, trigger, statusRetryFocusSelectors);
      },
    });
  }

  reset(): void {
    this.request?.unsubscribe();
    this.closureRequest?.unsubscribe();
    this.generation++;
    this.closures.set(null);
    this.closureUnavailable.set(false);
    this.status.set(null);
    this.outcome.set('idle');
  }
}
