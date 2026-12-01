import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbPageHeaderComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideArrowRight, LucideRefreshCw } from '@lucide/angular';

import { watchBillingChanges } from '../services/billing-realtime.service';
import { AuthService } from '../../../core/auth/auth.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { BillingOwnershipTransferDrafts } from './billing-ownership-transfer-drafts';
import {
  BillingOwnershipTransfers,
  type OwnershipDraft,
  type OwnershipProposal,
} from './billing-ownership-transfer.service';

@Component({
  selector: 'app-billing-ownership-inbox',
  standalone: true,
  imports: [
    RouterLink,
    TranslocoPipe,
    PageSkeletonComponent,
    IbButtonDirective,
    IbPageHeaderComponent,
    LucideArrowLeft,
    LucideArrowRight,
    LucideRefreshCw,
  ],
  templateUrl: './billing-ownership-inbox.component.html',
  styleUrl: '../_billing-shared.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BillingOwnershipInboxComponent {
  private readonly api = inject(BillingOwnershipTransfers);
  private readonly drafts = inject(BillingOwnershipTransferDrafts);
  private readonly destroy = inject(DestroyRef);
  private readonly auth = inject(AuthService);
  private readonly actor = computed(() => this.auth.session()?.user.id ?? '');
  private loadRevision = 0;

  protected readonly transfers = signal<readonly OwnershipProposal[]>([]);
  protected readonly pending = signal<readonly OwnershipDraft[]>([]);
  protected readonly cursor = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly storageUnavailable = signal(false);

  constructor() {
    effect(() => {
      const actor = this.actor();
      untracked(() => this.reset(actor));
    });
    watchBillingChanges(() => this.actor() ? null : undefined, ({ memberships }) => {
      if (memberships) this.load();
    }, { blocked: this.loading });
  }

  protected load(after?: string): void {
    const actor = this.actor();
    if (!actor) {
      return;
    }
    const revision = ++this.loadRevision;
    const current = () => this.actor() === actor && this.loadRevision === revision;
    this.error.set('');
    this.loading.set(true);
    this.api
      .inbox(after)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (page) => {
          if (!current()) {
            return;
          }
          this.transfers.update((items) => (after ? [...items, ...page.transfers] : page.transfers));
          this.cursor.set(page.nextCursor);
          this.loading.set(false);
        },
        error: (failure: unknown) => {
          if (!current()) {
            return;
          }
          if (failure instanceof HttpErrorResponse && (failure.status === 401 || failure.status === 403)) {
            this.transfers.set([]);
            this.pending.set([]);
            this.cursor.set(null);
          }
          this.error.set('billing.transfer.unavailable');
          this.loading.set(false);
        },
      });
  }

  private reset(actor: string): void {
    this.loadRevision++;
    this.transfers.set([]);
    this.pending.set([]);
    this.cursor.set(null);
    this.loading.set(false);
    this.error.set('');
    this.storageUnavailable.set(false);
    if (!actor) {
      return;
    }
    try {
      this.pending.set(this.drafts.list(actor));
    } catch {
      this.storageUnavailable.set(true);
    }
    this.load();
  }
}
