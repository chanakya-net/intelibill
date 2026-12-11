import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IbButtonDirective, IbPageHeaderComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideArrowRight, LucideRefreshCw, LucideSend } from '@lucide/angular';
import { catchError, forkJoin, of, tap } from 'rxjs';
import type { UserShop } from '../../../core/auth/auth.models';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { formatBillingInstant } from '../status/subscription-status.models';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ShopService } from '../../shops/services/shop.service';
import { isUuid } from '../checkout/checkout.models';
import { watchBillingChanges } from '../services/billing-realtime.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import { type AffiliationList, AffiliationApi, affiliationError } from './affiliation-api';
import { AffiliationOperation } from './affiliation-operation';

type NamedShop = UserShop & { readonly city?: string | null; readonly shopReference?: string | null };

@Component({
  selector: 'app-account-coverage',
  standalone: true,
  imports: [
    FormsModule,
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowLeft,
    LucideArrowRight,
    LucideRefreshCw,
    LucideSend,
  ],
  providers: [AffiliationOperation],
  templateUrl: './account-coverage.component.html',
  styleUrl: '../_billing-shared.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:focus)': 'revalidate()',
    '(document:visibilitychange)': 'revalidate()',
  },
})
export class AccountCoverageComponent {
  private readonly locale = inject(LocalizationService);
  private readonly api = inject(AffiliationApi);
  private readonly shops = inject(ShopService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly context = inject(ShopContextService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly params = toSignal(this.route.paramMap);
  private readonly query = toSignal(this.route.queryParamMap);
  readonly sharedShop = computed(() => {
    const id = this.query()?.get('sharedShop')?.toLowerCase();
    return isUuid(id) ? id : '';
  });
  private readonly refresh = signal(0);
  private lastLoadedKey: readonly string[] | null = null;
  private readonly accountId = computed(() => this.params()?.get('accountId') ?? '');
  private readonly draftKey = computed(() => [this.context.scope()?.userId ?? '', this.accountId(), 'request']);

  readonly operation = inject(AffiliationOperation);
  readonly data = signal<AffiliationList | null>(null);
  readonly loading = signal(false);
  readonly readError = signal('');
  readonly shop = signal('');
  readonly ownedShops = signal<readonly NamedShop[]>([]);
  readonly shopsUnavailable = signal(false);
  readonly selectedShopLabel = computed(() => {
    const shop = this.ownedShops().find(row => row.shopId === this.shop());
    return shop ? this.shopLabel(shop) : null;
  });
  readonly shownSharedShop = computed(() => {
    const id = this.sharedShop();
    return id && !this.ownedShops().some(row => row.shopId === id) ? id : '';
  });
  readonly selection = signal('');
  readonly eligibleTerms = computed(() => this.data()?.terms.filter(term => term.isEligible === true) ?? []);
  readonly canSubmit = computed(
    () =>
      !this.loading() &&
      !this.operation.saving() &&
      this.operation.pending() === null &&
      this.data() !== null &&
      this.selection() !== '' &&
      (this.selection() === 'none' || this.eligibleTerms().some(row => row.termId === this.selection())) &&
      (!!this.selectedShopLabel() || (this.shop() !== '' && this.shop() === this.sharedShop())),
  );
  readonly unlistedPendingTerm = computed(() => {
    const termId = this.operation.pending()?.termId;
    return termId && !this.eligibleTerms().some((term) => term.termId === termId) ? termId : null;
  });

  constructor() {
    effect(() => {
      this.draftKey();
      this.operation.suspend();
    });
    effect(() => {
      this.draftKey();
      this.chooseShop(this.sharedShop());
    });
    effect((cleanup) => {
      this.refresh();
      const account = this.accountId();
      const scope = this.context.scope();
      const key = this.draftKey();
      if (this.lastLoadedKey !== key) {
        this.lastLoadedKey = key;
        this.data.set(null);
        this.ownedShops.set([]);
        this.shopsUnavailable.set(false);
      }
      this.readError.set('');
      if (!scope || !account) {
        return;
      }
      const request = untracked(() => this.load(scope.userId, account, key));
      cleanup(() => request.unsubscribe());
    });
    effect(() => {
      const scope = this.context.scope();
      if (scope && this.authority.state(scope.userId, this.accountId()).denied) {
        this.clearAccount();
      }
    });
    watchBillingChanges(() => this.context.scope() && isUuid(this.accountId()) ? this.accountId() : undefined, ({ account }) => {
      if (account) this.reload();
    }, { blocked: () => this.loading() || this.operation.saving() });
  }

  chooseShop(id: string): void {
    this.shop.set(id);
    this.selection.set('');
  }

  shopLabel(shop: NamedShop): string {
    return [shop.shopName, shop.city, shop.shopReference].filter(Boolean).join(' · ');
  }

  revalidate(): void {
    if (!document.hidden && !this.loading() && !this.operation.saving()) {
      this.reload();
    }
  }

  instant(value: string): string | null {
    return formatBillingInstant(value, this.locale.currentLanguage(), true);
  }

  reload(): void {
    this.refresh.update((current) => current + 1);
  }

  private load(user: string, account: string, key: readonly string[]) {
    const revision = this.authority.state(user, account).revision;
    const refresh = this.refresh();
    const current = () => this.isCurrent(key, user, account, revision) && refresh === this.refresh();
    this.loading.set(true);
    return forkJoin({
      data: this.api.list(account),
      shops: this.shops.getMyShops().pipe(catchError(() => of(null))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ data, shops }) => {
          if (!current()) {
            return;
          }
          this.authority.confirm(user, account);
          if (!this.operation.saving()) {
            this.operation.restore(key);
          }
          this.data.set(data);
          this.ownedShops.set((shops ?? []).filter(row => row.role === 'Owner'));
          this.shopsUnavailable.set(shops === null);
          if (!this.selectedShopLabel() && this.shop() !== this.sharedShop()) this.chooseShop('');
          this.loading.set(false);
        },
        error: (failure: unknown) => {
          if (!current()) {
            return;
          }
          this.loading.set(false);
          if (this.authority.deny(user, account, failure)) {
            this.clearAccount();
          } else {
            this.readError.set(affiliationError(failure));
          }
        },
      });
  }

  private clearAccount(): void {
    this.data.set(null);
    this.ownedShops.set([]);
    this.operation.suspend();
    this.shop.set('');
    this.selection.set('');
    this.loading.set(false);
    this.readError.set('billing.denied');
  }

  private isCurrent(key: readonly string[], user: string, account: string, revision: number): boolean {
    return this.draftKey() === key && this.authority.state(user, account).revision === revision;
  }

  request(retryKey?: string): void {
    const scope = this.context.scope();
    const key = this.draftKey();
    const account = this.accountId();
    if (!scope || !account || !this.data() || (!retryKey && !this.canSubmit())) {
      return;
    }
    const authority = this.authority.state(scope.userId, account);
    if (authority.denied) {
      return;
    }
    const current = () => this.isCurrent(key, scope.userId, account, authority.revision);
    const termId = this.selection() === 'none' ? null : this.selection();
    const intent = retryKey
      ? { retryKey }
      : {
          newDraft: {
            shopId: this.shop(), termId, withoutCoverage: termId === null,
            shopLabel: this.selectedShopLabel() ?? undefined,
            termReference: this.data()?.terms.find(row => row.termId === termId)?.reference,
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
              if (current() && this.context.isCurrent(scope) && this.authority.deny(scope.userId, account, failure)) {
                this.clearAccount();
              }
            },
          }),
        ),
      current,
      (succeeded) => {
        if (succeeded) this.chooseShop(this.sharedShop());
        this.reload();
      },
    );
  }
}
