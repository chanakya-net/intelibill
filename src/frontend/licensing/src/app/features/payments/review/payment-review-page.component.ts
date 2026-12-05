import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { problemCode } from '@intelibill/api';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowLeft, LucideRefreshCw } from '@lucide/angular';
import { injectAdminLanguage, injectAdminTranslations } from '../../../core/i18n/admin-languages';
import { injectFinanceUpdates } from '../../../core/live/admin-finance-live';
import { WorkspaceHeaderComponent } from '../../../core/ui/workspace-header.component';
import { WorkspaceTabsComponent } from '../../../core/ui/workspace-tabs.component';
import { formatIstExact } from '../../accounts/account-status-api.service';
import { AdminSessionService } from '../../auth/admin-session.service';
import { AdminRecordPickerComponent } from '../../lookups/admin-record-picker.component';
import { injectRowDescriptors } from '../../lookups/row-descriptors';
import { billingHubQueryParams, billingHubRoute, buildBillingHubTabs } from '../billing-tabs';
import { PaymentReviewApi, type ReviewAction, type ReviewCase, type ReviewCommand, type ReviewDetail } from './payment-review-api.service';
import { PaymentReviewDrafts } from './payment-review-drafts';
import {
  paymentReviewErrorKey,
  paymentReviewFallbackLabels,
  paymentReviewId,
  rejectedReviewCodes,
} from './payment-review-labels';

interface Invocation {
  readonly admin: string;
  readonly account: string;
  readonly id: string;
  readonly session: string;
  readonly current: () => boolean;
}

@Component({
  selector: 'adm-payment-review-page',
  imports: [
    AdminRecordPickerComponent, IbButtonDirective, LucideArrowLeft, LucideRefreshCw,
    RouterLink, TranslocoPipe, WorkspaceHeaderComponent, WorkspaceTabsComponent,
  ],
  templateUrl: './payment-review-page.component.html',
  styleUrls: ['../../form-page.css', './payment-review-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PaymentReviewPageComponent {
  private readonly live = injectFinanceUpdates();
  private readonly api = inject(PaymentReviewApi);
  private readonly drafts = inject(PaymentReviewDrafts);
  private readonly session = inject(AdminSessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  protected readonly language = injectAdminLanguage();
  private readonly params = toSignal(this.route.queryParamMap);
  protected readonly account = computed(() => this.params()?.get('account')?.toLowerCase() ?? '');
  protected readonly order = computed(() => this.params()?.get('order')?.toLowerCase() ?? '');
  private readonly orderTarget = computed(() =>
    this.allowed() && this.account() && this.order() ? [{ accountId: this.account(), orderId: this.order() }] : [],
  );
  private readonly descriptors = injectRowDescriptors('manual-payment', this.orderTarget);
  protected readonly selectedOrder = computed(() => {
    const [target] = this.orderTarget();
    return target ? this.descriptors(target) : undefined;
  });
  protected readonly id = computed(() => this.params()?.get('case')?.toLowerCase() ?? '');
  protected readonly allowed = computed(() => this.session.capabilities().includes('billing') && !this.live().denied);
  private readonly tabTranslations = injectAdminTranslations();
  protected readonly billingTabs = computed(() => {
    this.tabTranslations();
    return buildBillingHubTabs((key) => this.transloco.translate(key));
  });
  protected readonly cases = signal<ReviewCase[]>([]);
  protected readonly nextCase = signal<string | null>(null);
  protected readonly detail = signal<ReviewDetail | null>(null);
  protected readonly pending = signal<ReviewCommand | null>(null);
  protected readonly ready = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly errorText = computed(() => {
    this.language();
    return this.error().startsWith('resolution.') ? this.transloco.translate(this.error()) : this.error();
  });
  protected readonly reauthenticate = signal(false);
  protected readonly instant = (value: string | null) => formatIstExact(value, this.language());
  protected readonly label = (code: string) => {
    this.language();
    const key = `resolution.paymentReview.labels.${code}`;
    const value = this.transloco.translate(key);
    return value === key ? (paymentReviewFallbackLabels[code] ?? code) : value;
  };
  protected readonly money = (amount: number, currency: string) =>
    currency === 'INR'
      ? new Intl.NumberFormat(this.language(), { style: 'currency', currency }).format(amount / 100)
      : new Intl.NumberFormat(this.language()).format(amount) + ' minor units (' + currency + ')';
  private generation = 0;
  private revision = 0;

  constructor() {
    effect(() => {
      this.account();
      this.order();
      this.id();
      this.session.adminId();
      this.session.sessionId();
      this.allowed();
      untracked(() => this.restore());
    });
    effect(() => {
      const event = this.live();
      if (event.version && !event.denied) untracked(() => this.refreshFromLive());
    });
    inject(DestroyRef).onDestroy(() => this.generation++);
  }

  protected openBillingTab(tabId: string): void {
    if (tabId === 'review') return;
    const activeOrder = this.detail()?.case.orderId || this.order();
    void this.router.navigate([billingHubRoute(tabId)], {
      queryParams: billingHubQueryParams(tabId, this.account(), activeOrder),
    });
  }

  protected search(account: string) {
    if (!paymentReviewId.test(account.trim())) {
      this.error.set('resolution.paymentReview.errors.accountInvalid');
      return;
    }
    void this.router.navigate([], { relativeTo: this.route, queryParams: { account: account.trim() } });
  }

  protected restore() {
    this.generation++;
    this.error.set('');
    this.busy.set(false);
    this.detail.set(null);
    this.pending.set(null);
    this.ready.set(false);
    this.cases.set([]);
    this.nextCase.set(null);
    if (!paymentReviewId.test(this.account()) || (this.id() && !paymentReviewId.test(this.id()))) return;
    void this.run(async (invocation) => {
      if (invocation.id) await this.loadDetail(invocation);
      else await this.loadCases(invocation);
    });
  }

  protected nextCases() {
    const cursor = this.nextCase();
    if (cursor) void this.run((invocation) => this.loadCases(invocation, cursor));
  }

  protected nextShops() {
    const shown = this.detail();
    const cursor = shown?.shops.nextCursor;
    if (!cursor) return;
    void this.run(async ({ account, id, session, current }) => {
      const page = await this.api.read(account, id, session, cursor);
      if (current() && this.detail() === shown) {
        this.detail.set({ ...page, shops: { items: [...shown.shops.items, ...page.shops.items], nextCursor: page.shops.nextCursor } });
      }
    });
  }

  protected submit(event: Event, form: HTMLFormElement) {
    event.preventDefault();
    const detail = this.detail();
    if (!detail || detail.decision || this.pending() || !this.ready()) return;
    const fields = new FormData(form);
    const action = fields.get('action') as ReviewAction;
    const command: ReviewCommand = {
      operationKey: crypto.randomUUID(),
      expectedVersion: detail.version,
      action,
      reason: String(fields.get('reason')).trim(),
      evidence: String(fields.get('evidence')).trim(),
      sourceHash: action === 'RecoverAcceptedTerms' ? detail.recoverySourceHash : null,
    };
    void this.run(async (invocation) => {
      const draft = await this.drafts.claim(this.scope(invocation), this.revision, command);
      if (!invocation.current()) return;
      this.revision = draft.revision;
      this.pending.set(draft.pending ?? null);
      if (draft.pending?.operationKey === command.operationKey) await this.send(invocation, command, false);
      else await this.loadDetail(invocation);
    });
  }

  protected retry(lookup: boolean) {
    const command = this.pending();
    if (command) void this.run((invocation) => this.send(invocation, command, lookup));
  }

  private refreshFromLive(): void {
    if (this.busy() || !this.allowed() || !paymentReviewId.test(this.account()) || (this.id() && !paymentReviewId.test(this.id()))) return;
    void this.run(async (invocation) => {
      if (invocation.id) await this.loadDetail(invocation);
      else await this.loadCases(invocation);
    });
  }

  private async loadCases(invocation: Invocation, after?: string) {
    const order = this.order();
    const cases = await this.api.list(invocation.account, invocation.session, paymentReviewId.test(order) ? order : '', after);
    if (!invocation.current()) return;
    this.cases.update((prior) => (after ? [...prior, ...cases] : cases));
    this.nextCase.set(cases.length === 40 ? cases[39].caseId : null);
  }

  private async loadDetail(invocation: Invocation) {
    const { account, id, session, current } = invocation;
    const view = await this.api.read(account, id, session);
    if (!current()) return;
    this.detail.set(view);
    const draft = await this.drafts.read(this.scope(invocation));
    if (!current()) return;
    this.revision = draft.revision;
    this.pending.set(draft.pending ?? null);
    this.ready.set(true);
  }

  private async send(invocation: Invocation, command: ReviewCommand, lookup: boolean) {
    const { account, id, session, current } = invocation;
    const result = lookup ? await this.api.recover(account, id, session, command.operationKey)
      : await this.api.decide(account, id, session, command);
    if (result.operationKey !== command.operationKey || result.caseId !== id || result.adminId !== invocation.admin) {
      throw new Error('Unexpected payment review decision identity');
    }
    await this.drafts.settle(this.scope(invocation), command.operationKey);
    if (current()) await this.loadDetail(invocation);
  }

  private scope(invocation: Invocation) {
    return { admin: invocation.admin, account: invocation.account, order: invocation.id };
  }

  private async run(work: (invocation: Invocation) => Promise<void>) {
    const admin = this.session.adminId();
    const session = this.session.sessionId();
    const account = this.account();
    const id = this.id();
    const order = this.order();
    if (!admin || !session || !this.allowed() || this.busy()) return;
    const generation = this.generation;
    const current = () =>
      generation === this.generation && this.allowed() && this.account() === account
      && this.id() === id && this.order() === order && this.session.adminId() === admin && this.session.sessionId() === session;
    const invocation = { admin, session, account, id, current };
    this.busy.set(true);
    this.error.set('');
    this.reauthenticate.set(false);
    try {
      await work(invocation);
    } catch (error) {
      if (current()) await this.refuse(invocation, error);
    } finally {
      if (current()) this.busy.set(false);
    }
  }

  private async refuse(invocation: Invocation, error: unknown) {
    const code = error instanceof HttpErrorResponse ? problemCode(error.error) : null;
    const pending = this.pending();
    if (pending && code && rejectedReviewCodes.has(code)) {
      try {
        await this.drafts.settle(this.scope(invocation), pending.operationKey);
        if (invocation.current()) await this.loadDetail(invocation);
      } catch {
        if (invocation.current()) this.error.set('resolution.paymentReview.errors.cleanupFailed');
        return;
      }
    }
    if (!invocation.current()) return;
    this.reauthenticate.set(code === 'ManualPayment.RecentMfaRequired');
    this.error.set(paymentReviewErrorKey(this.reauthenticate(), Boolean(this.pending()), code));
  }
}
