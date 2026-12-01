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
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowRight, LucideCheck, LucideExternalLink, LucideRefreshCw } from '@lucide/angular';
import { catchError, of, switchMap, tap } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import {
  AffiliationApi,
  type AffiliationConsent,
  type AffiliationList,
  type AffiliationRequest,
  type ConsentDecision,
  affiliationError,
} from '../affiliations/affiliation-api';
import { AffiliationOperation } from '../affiliations/affiliation-operation';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import type { BillingAccount } from '../services/billing-account.models';
import type { ShopSubscriptionStatus } from '../status/subscription-status.models';

@Component({
  selector: 'app-subscription-permission-step',
  standalone: true,
  imports: [
    FormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbTagComponent,
    PageSkeletonComponent,
    LucideArrowRight,
    LucideCheck,
    LucideExternalLink,
    LucideRefreshCw,
  ],
  providers: [AffiliationOperation],
  templateUrl: './subscription-permission-step.component.html',
  styleUrls: ['../_billing-shared.scss', './_subscription-hub.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubscriptionPermissionStepComponent {
  private readonly api = inject(AffiliationApi);
  private readonly context = inject(ShopContextService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly destroyRef = inject(DestroyRef);

  readonly selectedAccount = input<BillingAccount | null>(null);
  readonly shopStatus = input<ShopSubscriptionStatus | null>(null);
  readonly activeShopId = input<string | null>(null);
  readonly activeShopName = input('');

  readonly linked = output<void>();
  readonly goToStep = output<'account' | 'plans'>();

  protected readonly operation = inject(AffiliationOperation);
  protected readonly loading = signal(false);
  protected readonly readError = signal('');
  protected readonly data = signal<AffiliationList | null>(null);
  protected readonly consent = signal<AffiliationConsent | null>(null);
  protected readonly selectedTermId = signal('none');
  private readonly refreshTick = signal(0);

  protected readonly accountId = computed(() => this.selectedAccount()?.accountId ?? '');

  protected readonly isAlreadyLinked = computed(() => {
    const account = this.selectedAccount();
    const status = this.shopStatus();
    if (!account || !status?.accountId) {
      return false;
    }
    return status.accountId.toLowerCase() === account.accountId.toLowerCase();
  });

  protected readonly linkedToOtherAccount = computed(() => {
    const account = this.selectedAccount();
    const status = this.shopStatus();
    if (!status?.accountId) {
      return false;
    }
    return !account || status.accountId.toLowerCase() !== account.accountId.toLowerCase();
  });

  protected readonly eligibleTerms = computed(
    () => this.data()?.terms.filter((term) => term.isEligible === true) ?? [],
  );

  protected readonly activeRequest = computed<AffiliationRequest | null>(() => {
    const shopId = this.activeShopId();
    if (!shopId) {
      return null;
    }
    return (
      this.data()?.requests.find(
        (req) =>
          req.shopId.toLowerCase() === shopId.toLowerCase() &&
          (req.status === 'AwaitingConsent' || req.status === 'Granted'),
      ) ?? null
    );
  });

  private readonly requestDraftKey = computed(() => [
    this.context.scope()?.userId ?? '',
    this.accountId(),
    'request',
  ]);

  private readonly consentDraftKey = computed(() => {
    const req = this.activeRequest();
    return [
      this.context.scope()?.userId ?? '',
      this.accountId(),
      this.activeShopId() ?? '',
      req?.requestId ?? '',
      'consent',
    ];
  });

  constructor() {
    effect((cleanup) => {
      this.refreshTick();
      const account = this.accountId();
      const shopId = this.activeShopId();
      const scope = this.context.scope();
      const alreadyLinked = this.isAlreadyLinked();

      this.readError.set('');
      this.consent.set(null);
      if (!scope || !account || !shopId || alreadyLinked) {
        this.data.set(null);
        this.loading.set(false);
        this.operation.suspend();
        return;
      }

      const sub = untracked(() => this.loadAffiliations(scope.userId, account, shopId));
      cleanup(() => sub.unsubscribe());
    });
  }

  protected reload(): void {
    this.refreshTick.update((n) => n + 1);
  }

  protected requestLink(retryKey?: string): void {
    const scope = this.context.scope();
    const account = this.accountId();
    const shopId = this.activeShopId();
    if (!scope || !account || !shopId || !this.data()) {
      return;
    }
    const key = this.requestDraftKey();
    const termId = this.selectedTermId() === 'none' ? null : this.selectedTermId();
    const intent = retryKey
      ? { retryKey }
      : {
          newDraft: {
            shopId,
            termId,
            withoutCoverage: termId === null,
            shopLabel: this.activeShopName() || undefined,
          },
        };

    this.operation.submit(
      scope,
      key,
      intent,
      (draft) =>
        this.api.request(account, draft, scope).pipe(
          tap({
            error: (failure: unknown) => {
              if (this.context.isCurrent(scope)) {
                this.authority.deny(scope.userId, account, failure);
              }
            },
          }),
        ),
      () => this.accountId() === account && this.activeShopId() === shopId,
      () => this.reload(),
    );
  }

  protected decideConsent(decision: ConsentDecision, retryKey?: string): void {
    const scope = this.context.scope();
    const account = this.accountId();
    const shopId = this.activeShopId();
    const req = this.activeRequest();
    if (!scope || !account || !shopId || !req || scope.shopId !== shopId) {
      return;
    }
    const key = this.consentDraftKey();
    const intent = retryKey ? { retryKey } : { newDraft: { decision } };

    this.operation.submit(
      scope,
      key,
      intent,
      (draft) => this.api.decide(account, shopId, req.requestId, decision, draft.operationKey, scope),
      () => this.accountId() === account && this.activeRequest()?.requestId === req.requestId,
      (succeeded) => {
        this.reload();
        if (succeeded && decision === 'accept') {
          this.linked.emit();
        }
      },
    );
  }

  private loadAffiliations(userId: string, account: string, shopId: string) {
    this.loading.set(true);
    const reqKey = this.requestDraftKey();
    return this.api
      .list(account)
      .pipe(
        switchMap((list) => {
          const open = list.requests.find(
            (req) =>
              req.shopId.toLowerCase() === shopId.toLowerCase() &&
              (req.status === 'AwaitingConsent' || req.status === 'Granted'),
          );
          if (!open) {
            return of({ list, consent: null as AffiliationConsent | null });
          }
          return this.api.readConsent(account, shopId, open.requestId).pipe(
            switchMap((consent) => of({ list, consent })),
            catchError(() => of({ list, consent: null as AffiliationConsent | null })),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: ({ list, consent }) => {
          if (this.accountId() !== account || this.activeShopId() !== shopId) {
            return;
          }
          this.authority.confirm(userId, account);
          this.data.set(list);
          this.consent.set(consent);
          if (!this.operation.saving()) {
            this.operation.restore(consent ? this.consentDraftKey() : reqKey);
          }
          this.loading.set(false);
        },
        error: (failure: unknown) => {
          if (this.accountId() !== account || this.activeShopId() !== shopId) {
            return;
          }
          this.loading.set(false);
          if (this.authority.deny(userId, account, failure)) {
            this.readError.set('billing.denied');
          } else {
            this.readError.set(affiliationError(failure));
          }
        },
      });
  }
}
