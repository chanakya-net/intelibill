import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type Subscription, finalize } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ShopTrialDrafts } from '../trial/shop-trial-drafts';
import {
  ShopTrialService,
  type TrialAcceptance,
  type TrialOperation,
  type TrialPreview,
} from '../trial/shop-trial.service';

@Injectable()
export class SubscriptionTrialController {
  private readonly api = inject(ShopTrialService);
  private readonly drafts = inject(ShopTrialDrafts);
  private readonly context = inject(ShopContextService);
  private readonly destroyRef = inject(DestroyRef);

  readonly preview = signal<TrialPreview | null>(null);
  readonly draft = signal<TrialAcceptance | null>(null);
  readonly operation = signal<TrialOperation | null>(null);
  readonly checked = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');

  private loadedScope: ShopScope | null = null;
  private generation = 0;
  private requestSub?: Subscription;
  private pollTimer?: ReturnType<typeof setTimeout>;
  private onActivated?: () => void;

  constructor() {
    this.destroyRef.onDestroy(() => this.cancelPending());
  }

  registerActivationCallback(callback: () => void): void {
    this.onActivated = callback;
  }

  cancelPending(): void {
    clearTimeout(this.pollTimer);
    this.pollTimer = undefined;
    this.requestSub?.unsubscribe();
    this.requestSub = undefined;
    this.generation += 1;
  }

  clear(): void {
    this.cancelPending();
    this.preview.set(null);
    this.draft.set(null);
    this.operation.set(null);
    this.checked.set(false);
    this.error.set('');
    this.busy.set(false);
  }

  load(scope: ShopScope): void {
    this.loadedScope = scope;
    this.clear();
    try {
      const saved = this.drafts.read(scope);
      this.draft.set(saved);
      if (saved) {
        this.send(scope, saved, false);
      } else {
        this.readPreview(scope);
      }
    } catch {
      this.error.set('billing.trial.storageUnavailable');
    }
  }

  reload(): void {
    const scope = this.context.scope();
    if (scope?.shopId) {
      this.load(scope);
    }
  }

  confirm(): void {
    const scope = this.context.scope();
    const preview = this.preview();
    if (
      !scope?.shopId ||
      this.loadedScope?.epoch !== scope.epoch ||
      preview?.shopId.toLowerCase() !== scope.shopId.toLowerCase() ||
      !preview.eligible ||
      !preview.policy ||
      !this.checked() ||
      this.draft() ||
      this.busy()
    ) {
      return;
    }
    try {
      const saved = this.drafts.freeze(scope, preview.policy);
      this.draft.set(saved.acceptance);
      this.checked.set(false);
      this.send(scope, saved.acceptance, saved.created);
    } catch {
      this.error.set('billing.trial.storageUnavailable');
    }
  }

  retry(): void {
    const scope = this.context.scope();
    const draft = this.draft();
    if (scope?.shopId && this.loadedScope?.epoch === scope.epoch && draft && !this.busy()) {
      this.send(scope, draft, true);
    }
  }

  private isCurrent(scope: ShopScope, generation: number): boolean {
    return (
      !this.destroyRef.destroyed &&
      generation === this.generation &&
      this.context.isCurrent(scope) &&
      this.context.epoch() === scope.epoch
    );
  }

  private readPreview(scope: ShopScope): void {
    this.cancelPending();
    const generation = this.generation;
    this.busy.set(true);
    this.requestSub = this.api
      .preview(scope)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          if (this.isCurrent(scope, generation)) {
            this.busy.set(false);
          }
        }),
      )
      .subscribe({
        next: (preview) => {
          if (this.isCurrent(scope, generation) && preview.shopId.toLowerCase() === scope.shopId.toLowerCase()) {
            this.preview.set(preview);
          }
        },
        error: (error: unknown) => {
          if (this.isCurrent(scope, generation)) {
            this.error.set(this.requestError(error));
          }
        },
      });
  }

  private send(scope: ShopScope, draft: TrialAcceptance, post: boolean): void {
    this.cancelPending();
    const generation = this.generation;
    this.busy.set(true);
    this.error.set('');
    const req = post ? this.api.accept(scope, draft) : this.api.recover(scope, draft.operationKey);
    this.requestSub = req
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          if (this.isCurrent(scope, generation)) {
            this.busy.set(false);
          }
        }),
      )
      .subscribe({
        next: (result) => {
          if (!this.isCurrent(scope, generation)) {
            return;
          }
          if (result.operationKey !== draft.operationKey) {
            this.error.set(this.requestError(new Error('Invalid trial operation')));
            return;
          }
          this.settle(scope, result, generation);
        },
        error: (error: unknown) => {
          if (this.isCurrent(scope, generation)) {
            this.error.set(this.requestError(error));
          }
        },
      });
  }

  private settle(scope: ShopScope, result: TrialOperation, generation: number): void {
    this.operation.set(result);
    if (result.status === 'Pending') {
      this.pollTimer = setTimeout(() => {
        const draft = this.draft();
        if (draft && this.isCurrent(scope, generation)) {
          this.send(scope, draft, false);
        }
      }, 1500);
      return;
    }
    try {
      this.drafts.settle(scope, result.operationKey);
      this.draft.set(this.drafts.read(scope));
      this.preview.set(null);
      if (result.status === 'Applied') {
        this.onActivated?.();
      }
    } catch {
      this.error.set('billing.trial.storageUnavailable');
    }
  }

  private requestError(error: unknown): string {
    return error instanceof HttpErrorResponse && error.status === 403
      ? 'billing.trial.ownerRequired'
      : this.draft()
        ? 'billing.trial.outcomeUnknown'
        : 'billing.unavailable';
  }
}
