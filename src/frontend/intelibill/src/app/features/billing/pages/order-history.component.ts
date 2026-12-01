import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IbButtonDirective, IbPageHeaderComponent, IbRecordPickerComponent, type IbRecordChoice } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { EMPTY, map, tap } from 'rxjs';

import { scopedRequestContext } from '../../../core/context/scoped-request';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { isUuid } from '../checkout/checkout.models';
import { watchBillingChanges } from '../services/billing-realtime.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import type { BillingAccount } from '../services/billing-account.models';
import { BILLING_ACCOUNT_ENDPOINTS, BillingAccountService } from '../services/billing-account.service';
import { formatBillingInstant } from '../status/subscription-status.models';

interface OrderChoice {
  readonly id: string;
  readonly name: string;
  readonly reference: string;
  readonly amountPaise?: number;
  readonly currency?: string;
  readonly createdAt?: string;
  readonly state?: 'Quoted' | 'Accepted' | 'AwaitingPayment' | 'PendingVerification' | 'Verified' | 'Failed' | 'Expired';
}

interface OrderPage {
  readonly items: readonly OrderChoice[];
  readonly nextCursor: string | null;
}

@Component({
  selector: 'app-order-history',
  imports: [RouterLink, TranslocoPipe, PageSkeletonComponent, IbButtonDirective, IbPageHeaderComponent, IbRecordPickerComponent],
  templateUrl: './order-history.component.html',
  styleUrl: '../_billing-shared.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrderHistoryComponent {
  private readonly untilDestroyed = takeUntilDestroyed<readonly BillingAccount[]>();
  private readonly http = inject(HttpClient);
  private readonly billing = inject(BillingAccountService);
  private readonly authority = inject(BillingAccountAuthority);
  private readonly context = inject(ShopContextService);
  private readonly locale = inject(LocalizationService);
  private readonly transloco = inject(TranslocoService);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);
  private readonly scope = computed(() => {
    const owner = this.context.scope();
    const account = this.params()?.get('accountId')?.toLowerCase();
    return owner && isUuid(account) ? { ...owner, account } : null;
  });
  private readonly account = signal<BillingAccount | null>(null);
  private readonly accountRead = signal(0);
  private displayedScope: ReturnType<typeof this.scope> = null;
  protected readonly selection = signal<IbRecordChoice | null>(null);
  protected readonly loading = signal(true);
  protected readonly refreshVersion = signal(0);
  protected readonly error = signal('');
  protected readonly accountId = computed(() => this.scope()?.account ?? '');
  protected readonly denied = computed(() => {
    const scope = this.scope();
    return !!scope && this.authority.state(scope.userId, scope.account).denied;
  });
  protected readonly header = computed(() => {
    const account = this.account();
    return account && !this.denied() ? [account.name, account.reference].filter(Boolean).join(' · ') : '';
  });
  protected readonly pickerScope = computed(() => JSON.stringify([this.scope(), this.locale.currentLanguage(), this.denied()]));
  protected readonly labels = computed(() => {
    const language = this.locale.currentLanguage();
    const t = (key: string) => this.transloco.translate('billing.orders.' + key, {}, language);
    return { choose: t('choose'), filter: t('filter'), more: t('more'), empty: t('empty'), retry: t('retry'), clear: t('clear') };
  });

  constructor() {
    effect((cleanup) => {
      const scope = this.scope();
      this.accountRead();
      const changed = scope !== this.displayedScope;
      this.displayedScope = scope;
      if (changed) {
        this.account.set(null);
        this.selection.set(null);
        this.error.set('');
        this.loading.set(!!scope);
      }
      if (!scope) {
        this.error.set('billing.denied');
        return;
      }
      const request = this.billing.list().pipe(this.untilDestroyed).subscribe({
        next: accounts => {
          if (scope !== this.scope()) return;
          const account = accounts.find(row => row.accountId === scope.account);
          if (account) {
            this.authority.confirm(scope.userId, scope.account);
            this.account.set(account);
            this.error.set('');
            if (!changed) this.refreshVersion.update(version => version + 1);
          } else {
            this.account.set(null);
            this.selection.set(null);
            this.error.set('billing.denied');
          }
          this.loading.set(false);
        },
        error: () => {
          if (scope !== this.scope()) return;
          if (changed) this.error.set('billing.loadFailed');
          this.loading.set(false);
        },
      });
      cleanup(() => request.unsubscribe());
    });
    watchBillingChanges(() => this.scope()?.account, ({ account }) => {
      if (account) this.accountRead.update(version => version + 1);
    });
  }

  protected readonly load = (query: string, after: string | null) => {
    const scope = this.scope();
    if (!scope || this.denied()) return EMPTY;
    const url = BILLING_ACCOUNT_ENDPOINTS.accounts + '/' + scope.account + '/lookups/orders';
    return this.http.post<OrderPage>(url, { query, after }, { context: scopedRequestContext(scope) }).pipe(
      map(page => ({
        items: page.items.map(row => this.choice(row)),
        nextCursor: page.nextCursor,
      })),
      tap({ error: error => {
        if (scope === this.scope() && this.authority.deny(scope.userId, scope.account, error)) {
          this.selection.set(null);
        }
      }}),
    );
  };

  private choice(order: OrderChoice): IbRecordChoice {
    const language = this.locale.currentLanguage();
    const money = order.amountPaise != null && order.currency
      ? new Intl.NumberFormat(language, { style: 'currency', currency: order.currency }).format(order.amountPaise / 100)
      : null;
    const date = formatBillingInstant(order.createdAt ?? null, language, true);
    const state = order.state && this.transloco.translate('billing.orders.state.' + order.state, {}, language);
    return { id: order.id, label: [order.name, money, date, state, order.reference].filter(Boolean).join(' · ') };
  }
}
