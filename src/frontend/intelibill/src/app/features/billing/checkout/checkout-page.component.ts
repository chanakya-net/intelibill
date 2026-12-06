import { KeyValuePipe, isPlatformBrowser } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  PLATFORM_ID,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective, IbPageHeaderComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowLeft, LucideCreditCard, LucideRefreshCw } from '@lucide/angular';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import type { PublishedPlan } from '../plans/billing-plans.service';
import { watchBillingChanges } from '../services/billing-realtime.service';
import { formatBillingInstant } from '../status/subscription-status.models';
import { SubscriptionRenewalPreviewComponent } from '../subscriptions/subscription-renewal-preview.component';
import { CheckoutDrafts } from './checkout-drafts';
import { CheckoutPaymentComponent } from './checkout-payment.component';
import { CheckoutPaymentService } from './checkout-payment.service';
import {
  buildAutoQuoteSelection, needsServerPaymentCheckForHubDraft, resolveCheckoutDefaults, shouldReplaceHubDraft,
} from './checkout-prefill.util';
import { CheckoutReview, DraftError, checkoutFailure, type Failure, type Invocation } from './checkout-review';
import { isUuid, type CheckoutShop, type Period, type Quote } from './checkout.models';
import { CheckoutService } from './checkout.service';

@Component({
  selector: 'app-checkout-page',
  standalone: true,
  imports: [
    KeyValuePipe,
    IbButtonDirective,
    IbPageHeaderComponent,
    IbTagComponent,
    RouterLink,
    TranslocoPipe,
    LocaleMoneyPipe,
    PageSkeletonComponent,
    CheckoutPaymentComponent,
    SubscriptionRenewalPreviewComponent,
    LucideArrowLeft,
    LucideCreditCard,
    LucideRefreshCw,
  ],
  providers: [CheckoutReview],
  templateUrl: './checkout-page.component.html',
  styleUrls: ['../_billing-shared.scss', './checkout-page.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:storage)': 'onStorage($event)' },
})
export class CheckoutPageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly api = inject(CheckoutService);
  private readonly paymentApi = inject(CheckoutPaymentService);
  private readonly drafts = inject(CheckoutDrafts);
  private readonly review = inject(CheckoutReview);
  private readonly locale = inject(LocalizationService);
  private readonly transloco = inject(TranslocoService);
  private readonly scope = computed(() => {
    const account = this.params()?.get('accountId')?.toLowerCase();
    const owner = this.context.scope();
    return owner && isUuid(account) ? { ...owner, account } : null;
  });
  private readonly context = inject(ShopContextService);
  private readonly params = toSignal(this.route.paramMap);
  private readonly orderParam = toSignal(this.route.queryParamMap);
  private generation = 0;
  private readonly clock = signal(Date.now());

  private readonly checkoutPayment = viewChild(CheckoutPaymentComponent);
  protected readonly blocksNewQuote = computed(
    () => !!this.quote()?.acceptance && (this.checkoutPayment()?.blocksNewQuote() ?? true),
  );
  protected readonly paymentComplete = computed(
    () => !!this.quote()?.acceptance && (this.checkoutPayment()?.paymentComplete() ?? false),
  );
  protected readonly cameFromHub = signal(false);

  protected readonly quote = this.review.quote;
  protected readonly covered = this.review.covered;
  protected readonly candidates = signal<readonly CheckoutShop[]>([]);
  protected readonly plans = signal<readonly PublishedPlan[]>([]);
  protected readonly createDraft = this.review.createDraft;
  protected readonly acceptDraft = this.review.acceptDraft;
  protected readonly planId = signal('');
  protected readonly period = signal<Period>('Month');
  protected readonly term = signal('');
  protected readonly selected = signal<ReadonlySet<string>>(new Set());
  protected readonly confirmed = signal(false);
  protected readonly busy = signal(false);
  protected readonly problem = this.review.problem;
  protected readonly openShops = computed(() => this.candidates().filter((shop) => shop.termId === null));
  protected readonly renewals = computed(() => {
    const groups = new Map<string, { readonly term: CheckoutShop; readonly shops: string[] }>();
    for (const shop of this.candidates()) {
      if (!shop.termId) continue;
      const group = groups.get(shop.termId) ?? { term: shop, shops: [] };
      group.shops.push(this.shopLabel(shop));
      groups.set(shop.termId, group);
    }
    return groups;
  });
  protected readonly expired = computed(() => {
    const quote = this.quote();
    return !!quote && !quote.acceptance && (this.problem() === 'expired' || this.clock() >= Date.parse(quote.expiresAt));
  });

  constructor() {
    if (!isPlatformBrowser(inject(PLATFORM_ID))) {
      return;
    }
    const timer = window.setInterval(() => this.clock.set(Date.now()), 1000);
    inject(DestroyRef).onDestroy(() => {
      this.generation++;
      window.clearInterval(timer);
    });
    effect(() => {
      this.scope();
      const query = this.orderParam();
      const order = query?.get('order');
      untracked(() => {
        if (query?.has('plan') || query?.get('auto') === '1') {
          this.cameFromHub.set(true);
        }
        void this.load(order);
      });
    });
    watchBillingChanges(() => this.scope()?.account, update => {
      const quote = this.quote();
      if (quote && update.account) {
        void this.perform(async invocation => {
          if (await this.review.revalidate(invocation, quote) && invocation.current()) this.confirmed.set(false);
        }, 'unavailable', false);
      }
      if (!quote && !this.createDraft()) void this.perform(invocation => this.loadOptions(invocation), 'unavailable', false);
    }, { blocked: this.busy });
  }

  protected onStorage(event: StorageEvent) {
    const scope = this.scope();
    const order = this.quote()?.orderId;
    if (
      scope &&
      !this.busy() &&
      (event.key === this.drafts.key(scope) || (order && event.key === this.drafts.key(scope, order)))
    ) {
      void this.load(this.orderParam()?.get('order'));
    }
  }

  protected choose(event: Event, field: 'plan' | 'period' | 'term') {
    const value = (event.target as HTMLSelectElement).value;
    if (field === 'plan') {
      this.planId.set(value);
    }
    if (field === 'term') {
      this.term.set(value);
    }
    if (field === 'period') {
      this.period.set(value === 'Year' ? 'Year' : 'Month');
    }
  }

  protected onConfirmedChange(event: Event): void {
    this.confirmed.set((event.target as HTMLInputElement).checked);
  }

  protected toggle(shop: string, event: Event) {
    const next = new Set(this.selected());
    if ((event.target as HTMLInputElement).checked) {
      next.add(shop);
    } else {
      next.delete(shop);
    }
    this.selected.set(next);
  }

  protected async create() {
    const plan = this.plans().find((item) => item.versionId === this.planId());
    const term = this.term() || null;
    if (!plan || this.busy() || this.createDraft() || (!term && !this.selected().size)) {
      return;
    }
    const ids = term ? [] : Array.from(this.selected()).sort();
    await this.perform(
      (invocation) =>
        this.review.create(invocation, {
          planVersionId: plan.versionId,
          period: this.period(),
          shopIds: ids,
          extraShops: term ? 0 : Math.max(0, ids.length - plan.includedShops),
          expectedRevision: 1,
          termId: term,
        }),
      'storage',
    );
  }

  protected async accept() {
    const quote = this.quote();
    if (!quote || !this.canAccept()) {
      return;
    }
    await this.perform((invocation) => this.review.accept(invocation, quote), 'storage');
  }

  protected async retry() {
    await this.perform((invocation) => this.review.retry(invocation), 'unknown');
  }

  protected async finishAndReturn() {
    const quote = this.quote();
    if (this.busy()) {
      return;
    }
    await this.perform(async (invocation) => {
      if (quote && this.paymentComplete()) {
        await this.drafts.startOver(invocation.scope, quote.orderId);
      }
      if (invocation.current()) {
        await this.router.navigate(['/billing'], { queryParams: { tab: 'status' } });
      }
    }, 'storage');
  }

  protected async startOver() {
    const quote = this.quote();
    if (!quote || this.busy() || (this.acceptDraft() && !this.acceptDraft()?.settled)) {
      return;
    }
    if (quote.acceptance && !this.checkoutPayment()?.canReviewNewQuote()) {
      return;
    }
    await this.perform(async (invocation) => {
      await this.drafts.startOver(invocation.scope, quote.orderId);
      if (!invocation.current()) {
        return;
      }
      if (this.cameFromHub() || this.paymentComplete()) {
        await this.router.navigate(['/billing'], { queryParams: { tab: 'plans' } });
        return;
      }
      if (
        this.orderParam()?.has('order') ||
        this.orderParam()?.has('auto') ||
        this.orderParam()?.has('plan') ||
        this.orderParam()?.has('period')
      ) {
        await this.router.navigate([], {
          relativeTo: this.route,
          queryParams: { order: null, auto: null, plan: null, period: null },
          queryParamsHandling: 'merge',
        });
      } else {
        void this.load(null);
      }
    }, 'storage');
  }

  protected canAccept() {
    return (
      !!this.covered() &&
      this.confirmed() &&
      !this.busy() &&
      !this.expired() &&
      !this.acceptDraft() &&
      !this.quote()?.acceptance &&
      !this.problem()
    );
  }

  protected reload() {
    void this.load(this.orderParam()?.get('order'));
  }

  protected shopLabel(shop: CheckoutShop): string {
    return [shop.name, shop.city, shop.shopReference].filter(Boolean).join(' · ');
  }

  protected renewalLabel(group: { readonly term: CheckoutShop; readonly shops: readonly string[] }): string {
    const { term, shops } = group;
    const dates = term.termStartsAt && term.termEndsAt
      ? this.transloco.translate('billing.affiliation.termDates', {
        from: this.instant(term.termStartsAt), until: this.instant(term.termEndsAt),
      }, this.locale.currentLanguage())
      : '';
    return [shops.join(', '), dates, term.termReference].filter(Boolean).join(' · ');
  }

  protected instant(value: string) {
    return formatBillingInstant(value, this.locale.currentLanguage(), true);
  }

  private async load(order: string | null | undefined) {
    this.generation++;
    this.review.reset();
    this.confirmed.set(false);
    this.plans.set([]);
    this.candidates.set([]);
    this.selected.set(new Set());
    this.planId.set('');
    this.period.set('Month');
    this.term.set('');
    this.busy.set(false);
    await this.perform(async (invocation) => {
      const restored = await this.review.restore(invocation, order);
      if (!restored) {
        await this.loadOptions(invocation);
        return;
      }
      const existing = this.quote();
      if (!order && existing && this.createDraft() && (await this.shouldDiscardHubDraft(invocation, existing))) {
        await this.drafts.startOver(invocation.scope, existing.orderId);
        if (!invocation.current()) {
          return;
        }
        this.review.reset();
        await this.loadOptions(invocation);
      }
    }, 'unavailable');
  }

  private async shouldDiscardHubDraft(invocation: Invocation, existing: Quote): Promise<boolean> {
    const query = this.orderParam();
    const localPayment = this.drafts.readPayment(invocation.scope, existing.orderId);
    if (shouldReplaceHubDraft(query, existing, localPayment, Date.now())) {
      return true;
    }
    if (!needsServerPaymentCheckForHubDraft(query, existing, localPayment)) {
      return false;
    }
    const serverPayment = await this.paymentApi.read(invocation.scope, existing.orderId).catch(() => null);
    if (!invocation.current()) {
      return false;
    }
    return shouldReplaceHubDraft(query, existing, localPayment, Date.now(), serverPayment);
  }

  private async loadOptions(invocation: Invocation) {
    const { scope, current } = invocation;
    const [plans, shops] = await Promise.all([this.api.plans(current), this.api.shops(scope, null, current)]);
    if (!current()) {
      return;
    }
    this.plans.set(plans);
    this.candidates.set(shops);
    const defaults = resolveCheckoutDefaults(this.orderParam(), scope, plans, shops, {
      planId: this.planId(),
      period: this.period(),
      selectedShops: this.selected(),
      termId: this.term(),
    });
    this.planId.set(defaults.planId);
    this.period.set(defaults.period);
    this.selected.set(defaults.selectedShops);
    this.term.set(defaults.termId);
    if (!this.createDraft()) {
      const autoCommand = buildAutoQuoteSelection(this.orderParam(), plans, shops, defaults);
      if (autoCommand) {
        await this.review.create(invocation, autoCommand);
      }
    }
  }

  private async perform(work: (invocation: Invocation) => Promise<void>, onError: Failure, clearProblem = true) {
    const scope = this.scope();
    if (!scope || this.busy()) {
      return;
    }
    const generation = this.generation;
    const current = () => this.scope() === scope && this.generation === generation;
    this.busy.set(true);
    if (clearProblem) this.problem.set(null);
    try {
      await work({ scope, current });
    } catch (error) {
      if (current()) {
        this.problem.set(error instanceof DraftError ? 'storage' : (checkoutFailure(error) ?? onError));
      }
    } finally {
      if (current()) {
        this.busy.set(false);
      }
    }
  }
}
