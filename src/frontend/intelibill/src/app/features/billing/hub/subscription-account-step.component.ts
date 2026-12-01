import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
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
import { RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideArrowRight,
  LucideArrowRightLeft,
  LucideInbox,
  LucidePlus,
  LucideRefreshCw,
} from '@lucide/angular';

import { AuthService } from '../../../core/auth/auth.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { BillingAccountDraftStore } from '../services/billing-account-draft.store';
import type { BillingAccount, BillingAccountDraft } from '../services/billing-account.models';
import { BillingAccountService } from '../services/billing-account.service';

const NAME_LIMIT = 120;

const DEFINITIVE_FAILURES: Readonly<Record<string, string>> = {
  'Billing.AccountNameInvalid': 'billing.nameInvalid',
  'Billing.OperationKeyInvalid': 'billing.unavailable',
  'Billing.OperationPayloadMismatch': 'billing.payloadMismatch',
  'Billing.AccountAccessDenied': 'billing.denied',
};

@Component({
  selector: 'app-subscription-account-step',
  standalone: true,
  imports: [
    DatePipe,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbTagComponent,
    PageSkeletonComponent,
    LucideArrowRight,
    LucideArrowRightLeft,
    LucideInbox,
    LucidePlus,
    LucideRefreshCw,
  ],
  templateUrl: './subscription-account-step.component.html',
  styleUrls: ['../_billing-shared.scss', './_subscription-hub.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubscriptionAccountStepComponent {
  private readonly auth = inject(AuthService);
  private readonly billing = inject(BillingAccountService);
  private readonly drafts = inject(BillingAccountDraftStore);
  private readonly destroyRef = inject(DestroyRef);

  readonly accounts = input<readonly BillingAccount[]>([]);
  readonly selectedAccountId = input<string | null>(null);
  readonly loading = input(false);
  readonly loadFailed = input(false);
  readonly hasActiveShop = input(false);

  readonly accountSelected = output<string>();
  readonly accountCreated = output<BillingAccount>();
  readonly reloadRequested = output<void>();
  readonly nextStep = output<void>();

  protected readonly nameLimit = NAME_LIMIT;
  protected readonly submitting = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly pending = signal<BillingAccountDraft | null>(null);
  protected readonly name = signal('');
  protected readonly canSubmit = computed(
    () => !this.submitting() && (this.pending() !== null || this.normalizedName() !== null),
  );

  private readonly ownerUserId = computed(() => this.auth.session()?.user.id ?? null);
  private destroyed = false;

  constructor() {
    effect(() => {
      const owner = this.ownerUserId();
      untracked(() => {
        this.name.set('');
        this.pending.set(null);
        this.notice.set('');
        this.error.set('');
        this.submitting.set(false);
        if (owner) {
          this.adoptOldestDraft();
        }
      });
    });

    this.destroyRef.onDestroy(() => {
      this.destroyed = true;
    });
  }

  protected onNameInput(event: Event): void {
    if (!this.pending()) {
      this.name.set((event.target as HTMLInputElement).value);
    }
  }

  protected selectAccount(accountId: string): void {
    this.accountSelected.emit(accountId);
  }

  protected submit(): void {
    const owner = this.ownerUserId();
    if (!owner || this.submitting()) {
      return;
    }
    const draft = this.pending() ?? this.newDraft(owner);
    if (!draft) {
      this.error.set('billing.nameInvalid');
      return;
    }

    this.drafts.save(draft);
    this.adopt(draft);
    this.submitting.set(true);
    this.error.set('');
    this.notice.set('');
    // Intentionally not unsubscribed on destroy so an in-flight create still clears its frozen draft when settled.
    this.billing.create({ operationKey: draft.operationKey, name: draft.name }).subscribe({
      next: ({ account }) => this.settle(draft, account),
      error: (failure: unknown) => this.fail(draft, failure),
    });
  }

  private newDraft(owner: string): BillingAccountDraft | null {
    const name = this.normalizedName();
    return name ? { ownerUserId: owner, operationKey: crypto.randomUUID(), name } : null;
  }

  private normalizedName(): string | null {
    const name = this.name().trim();
    return name.length > 0 && name.length <= NAME_LIMIT ? name : null;
  }

  private adopt(draft: BillingAccountDraft): void {
    this.pending.set(draft);
    this.name.set(draft.name);
  }

  private adoptOldestDraft(): void {
    const owner = this.ownerUserId();
    const draft = owner ? this.drafts.load(owner) : null;
    if (draft) {
      this.adopt(draft);
    }
  }

  private isCurrent(draft: BillingAccountDraft): boolean {
    return (
      !this.destroyed &&
      this.ownerUserId() === draft.ownerUserId &&
      this.pending()?.operationKey === draft.operationKey
    );
  }

  private finish(draft: BillingAccountDraft): void {
    this.drafts.clear(draft);
    if (!this.isCurrent(draft)) {
      return;
    }
    this.submitting.set(false);
    this.pending.set(null);
    this.name.set('');
    this.adoptOldestDraft();
  }

  private settle(draft: BillingAccountDraft, account: BillingAccount): void {
    const current = this.isCurrent(draft);
    this.finish(draft);
    if (this.destroyed || draft.ownerUserId !== this.ownerUserId()) {
      return;
    }
    if (current) {
      this.notice.set('billing.created');
    }
    this.accountCreated.emit(account);
  }

  private fail(draft: BillingAccountDraft, failure: unknown): void {
    const code = failure instanceof HttpErrorResponse ? problemCode(failure.error) : null;
    const message = code ? DEFINITIVE_FAILURES[code] : undefined;
    if (!message) {
      if (this.isCurrent(draft)) {
        this.submitting.set(false);
        this.error.set('billing.pendingRetry');
      }
      return;
    }
    const current = this.isCurrent(draft);
    this.finish(draft);
    if (current) {
      this.error.set(message);
    }
  }
}
