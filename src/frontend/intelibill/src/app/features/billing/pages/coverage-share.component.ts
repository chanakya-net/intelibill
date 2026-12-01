import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IbButtonDirective, IbPageHeaderComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { catchError, forkJoin, map, of } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { ShopService } from '../../shops/services/shop.service';
import { isUuid } from '../checkout/checkout.models';
import type { BillingAccount } from '../services/billing-account.models';
import { watchBillingChanges } from '../services/billing-realtime.service';
import { BillingAccountService } from '../services/billing-account.service';

@Component({
  selector: 'app-coverage-share',
  imports: [RouterLink, TranslocoPipe, PageSkeletonComponent, IbButtonDirective, IbPageHeaderComponent],
  templateUrl: './coverage-share.component.html',
  styleUrl: '../_billing-shared.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CoverageShareComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly context = inject(ShopContextService);
  private readonly billing = inject(BillingAccountService);
  private readonly shops = inject(ShopService);
  private readonly refresh = signal(0);
  private loadedTarget = '';
  private loadedUser = '';
  private readonly params = toSignal(this.route.paramMap);
  private readonly untilDestroyed = takeUntilDestroyed<{
    accounts: readonly BillingAccount[];
    shopLabel: string;
  }>();
  protected readonly kind = this.route.snapshot.data['kind'] as 'shop' | 'account';
  protected readonly target = computed(() => {
    const id = this.params()?.get('targetId')?.toLowerCase();
    return isUuid(id) ? id : '';
  });
  protected readonly accounts = signal<readonly BillingAccount[]>([]);
  protected readonly mine = signal('');
  protected readonly choice = signal('');
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly copied = signal(false);

  constructor() {
    effect((cleanup) => {
      const target = this.target();
      const scope = this.context.scope();
      this.refresh();
      const changed = this.loadedTarget !== target || this.loadedUser !== scope?.userId;
      this.loadedTarget = target;
      this.loadedUser = scope?.userId ?? '';
      if (changed) {
        this.accounts.set([]);
        this.choice.set('');
        this.mine.set('');
        this.copied.set(false);
      }
      this.error.set('');
      if (changed) this.loading.set(!!target && !!scope);
      if (!scope || !target) {
        this.error.set('billing.denied');
        return;
      }
      const request = untracked(() => this.load(target).pipe(this.untilDestroyed).subscribe({
        next: ({ accounts, shopLabel }) => {
          if (target !== this.target() || scope !== this.context.scope()) return;
          const eligible = this.kind === 'account' ? accounts.filter(row => row.role === 'Owner') : accounts;
          const ownAccount = eligible.find(row => row.accountId === target);
          this.accounts.set(this.kind === 'account' ? eligible.filter(row => row.accountId !== target) : eligible);
          this.mine.set(this.kind === 'account' && ownAccount ? this.accountLabel(ownAccount) : shopLabel);
          if (!this.accounts().some(row => row.accountId === this.choice())) this.choice.set('');
          this.loading.set(false);
        },
        error: (failure: unknown) => {
          if (target !== this.target() || scope !== this.context.scope()) return;
          if (failure instanceof HttpErrorResponse && (failure.status === 401 || failure.status === 403)) {
            this.accounts.set([]);
            this.choice.set('');
            this.mine.set('');
          }
          this.error.set('billing.loadFailed');
          this.loading.set(false);
        },
      }));
      cleanup(() => request.unsubscribe());
    });
    watchBillingChanges(() => this.context.scope() && this.target() ? null : undefined, ({ memberships }) => {
      if (memberships) this.refresh.update(version => version + 1);
    });
  }

  protected accountLabel(account: BillingAccount): string {
    return [account.name, account.reference].filter(Boolean).join(' · ');
  }

  protected choose(id: string): void {
    this.choice.set(this.accounts().some(row => row.accountId === id) ? id : '');
  }

  protected async copy(link: HTMLInputElement): Promise<void> {
    if (!this.mine() || !this.target()) return;
    const scope = this.context.scope();
    const target = this.target();
    const url = new URL('/billing/share/' + this.kind + '/' + target, window.location.origin).href;
    this.error.set('');
    try {
      await navigator.clipboard.writeText(url);
      if (scope === this.context.scope() && target === this.target()) this.copied.set(true);
    } catch {
      if (scope !== this.context.scope() || target !== this.target()) return;
      link.focus();
      link.select();
    }
  }

  protected shareUrl(): string {
    return new URL('/billing/share/' + this.kind + '/' + this.target(), window.location.origin).href;
  }

  private load(target: string) {
    const shopChoices = this.kind === 'shop' ? this.shops.getMyShops() : of([]);
    return forkJoin({
      accounts: this.billing.list(),
      shopLabel: shopChoices.pipe(
        catchError(() => of([])),
        map(rows => {
          const shop = rows.find(row => row.shopId === target && row.role === 'Owner');
          if (!shop) return '';
          const descriptor = shop as typeof shop & { readonly city?: string; readonly shopReference?: string };
          return [descriptor.shopName, descriptor.city, descriptor.shopReference].filter(Boolean).join(' · ');
        }),
      ),
    });
  }
}
