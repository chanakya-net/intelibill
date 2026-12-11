import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbPageHeaderComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideArrowRightLeft, LucideCheck, LucideRefreshCw } from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { watchBillingChanges } from '../services/billing-realtime.service';
import type { BillingAccount } from '../services/billing-account.models';
import { type BillingInvitation, BillingMembersService } from './billing-members.service';

@Component({
  selector: 'app-billing-inbox',
  standalone: true,
  imports: [
    RouterLink,
    TranslocoPipe,
    PageSkeletonComponent,
    DatePipe,
    IbButtonDirective,
    IbPageHeaderComponent,
    LucideArrowLeft,
    LucideArrowRightLeft,
    LucideCheck,
    LucideRefreshCw,
  ],
  templateUrl: './billing-inbox.component.html',
  styleUrl: '../_billing-shared.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BillingInboxComponent {
  private readonly api = inject(BillingMembersService);
  private readonly destroy = inject(DestroyRef);
  private readonly auth = inject(AuthService);
  private readonly actor = computed(() => this.auth.session()?.user.id ?? '');

  protected readonly invitations = signal<readonly BillingInvitation[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly accepting = signal<string | null>(null);
  protected readonly accepted = signal<BillingAccount | null>(null);
  protected readonly error = signal('');

  constructor() {
    effect(() => {
      const actor = this.actor();
      untracked(() => {
        this.invitations.set([]);
        this.nextCursor.set(null);
        this.loading.set(false);
        this.loadFailed.set(false);
        this.accepting.set(null);
        this.accepted.set(null);
        this.error.set('');
        if (actor) this.load();
      });
    });
    watchBillingChanges(() => this.actor() ? null : undefined, ({ memberships }) => {
      if (memberships) this.load();
    }, { blocked: () => this.loading() || !!this.accepting() });
  }

  protected load(after?: string): void {
    const actor = this.actor();
    if (!actor || this.loading() || this.accepting()) {
      return;
    }
    this.loading.set(true);
    this.loadFailed.set(false);
    this.api
      .inbox(after)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: ({ invitations, nextCursor }) => {
          if (actor !== this.actor()) return;
          this.invitations.update((items) => (after ? [...items, ...invitations] : invitations));
          this.nextCursor.set(nextCursor);
          this.loading.set(false);
        },
        error: (failure: unknown) => {
          if (actor !== this.actor()) return;
          if (failure instanceof HttpErrorResponse && (failure.status === 401 || failure.status === 403)) {
            this.invitations.set([]);
            this.accepted.set(null);
            this.nextCursor.set(null);
          }
          this.loadFailed.set(true);
          this.loading.set(false);
        },
      });
  }

  protected accept(invitation: BillingInvitation, name: string): void {
    const actor = this.actor();
    if (!actor || this.loading() || this.accepting()) {
      return;
    }
    this.accepting.set(invitation.invitationId);
    this.error.set('');
    this.api
      .accept(invitation, name.trim().normalize('NFC') || null)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (account) => {
          if (actor !== this.actor()) return;
          this.accepted.set(account);
          this.accepting.set(null);
          this.load();
        },
        error: (failure: unknown) => {
          if (actor !== this.actor()) return;
          this.accepting.set(null);
          this.error.set(
            failure instanceof HttpErrorResponse && failure.status === 404
              ? 'billing.invitations.invitationUnavailable'
              : 'billing.invitations.acceptUnknown',
          );
          this.load();
        },
      });
  }
}
