import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy, Component, DestroyRef, PendingTasks, computed, effect, inject, signal, untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoDirective, TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft } from '@lucide/angular';
import { type Observable, firstValueFrom, map } from 'rxjs';
import { injectAdminLanguage } from '../../core/i18n/admin-languages';
import { formatIstExact } from '../accounts/account-status-api.service';
import { AdminSessionService } from '../auth/admin-session.service';
import { formatInr } from '../catalogue/catalogue-money';
import { formatUtcExact } from '../notifications/notification-preview-api.service';
import {
  type AccessOverview, AccessReportingApi, type AccountTimeline, type ShopAccess, type TimelineItem, reportingReaders,
} from './access-reporting-api.service';
import { type WorkflowLink, timelineLinks, workflowLinks } from './account-timeline-links';

export { paymentLink, refundLink, timelineLinks, workflowLinks, type WorkflowLink } from './account-timeline-links';

type Attempt<T> = { ok: true; value: T } | { ok: false; code: number };
type Outcome = 'idle' | 'loading' | 'denied' | 'missing' | 'unavailable' | 'session' | 'restart';
const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/**
 * Read-only account and shop access timeline. The server decides every section from the live grant; this page
 * keeps one request generation per admin, session, grants, account and shop, drops late answers and never writes.
 */
@Component({
  selector: 'adm-account-timeline-page',
  imports: [RouterLink, IbButtonDirective, LucideArrowLeft, TranslocoDirective, TranslocoPipe],
  templateUrl: './account-timeline-page.component.html',
  styleUrls: ['../form-page.css', './account-timeline-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class AccountTimelinePageComponent {
  private readonly api = inject(AccessReportingApi);
  private readonly session = inject(AdminSessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly tasks = inject(PendingTasks);
  protected readonly language = injectAdminLanguage();
  private readonly params = toSignal(this.route.paramMap.pipe(map(value => value.get('accountId') ?? '')), { initialValue: '' });
  private readonly queries = toSignal(this.route.queryParamMap.pipe(map(value => value.get('shop'))), { initialValue: null });
  protected readonly account = computed(() => uuid.test(this.params())
    && (this.queries() === null || this.shop() !== null) ? this.params().toLowerCase() : null);
  protected readonly shop = computed(() => uuid.test(this.queries() ?? '') ? this.queries()!.toLowerCase() : null);
  protected readonly mayRead = computed(() => this.session.state() === 'authenticated'
    && this.session.capabilities().some(grant => (reportingReaders as readonly string[]).includes(grant)));
  protected readonly overview = signal<AccessOverview | null>(null);
  /** Whether the visible shops are a later page of the roster, evaluated at their own instant. */
  protected readonly laterPage = signal(false);
  protected readonly items = signal<readonly TimelineItem[]>([]);
  protected readonly timelineNext = signal<string | null>(null);
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly timelineOutcome = signal<Outcome>('idle');
  protected readonly links = computed(() => workflowLinks(this.overview(), this.session.capabilities(), this.account(), this.shop()));
  protected readonly accountEnforcement = computed<'enforced' | 'observeOnly' | null>(() => {
    const current = this.overview();
    if (!current || !current.partitions.includes('Propagation')) {
      return null;
    }
    const propagated = current.items.filter((item) => item.propagation != null);
    if (propagated.length === 0) {
      return null;
    }
    return propagated.some((item) => !!item.propagation?.enforcementActivatedAt) ? 'enforced' : 'observeOnly';
  });
  protected readonly utc = (value: string | null) => formatUtcExact(value, this.language());
  protected readonly ist = (value: string | null) => formatIstExact(value, this.language());
  protected readonly inr = formatInr;
  private generation = 0;
  private authority: string | null = null;
  private retried = false;
  private pending = 0;

  constructor() {
    effect(() => {
      const scope = [this.session.adminId(), this.session.sessionId(), this.session.state(), this.session.capabilities(),
        this.account(), this.shop(), this.mayRead()] as const;
      untracked(() => this.load(scope[4], scope[5]));
    });
    inject(DestroyRef).onDestroy(() => this.generation++);
  }

  protected retry() {
    this.load(this.account(), this.shop());
  }

  protected revalidate() {
    if (document.visibilityState !== 'visible' || this.pending > 0) return;
    if (this.outcome() === 'idle' && this.overview()) this.retry();
  }

  /** Replaces the visible shops with the next roster page; a changed roster restarts from the first page. */
  protected nextShops() {
    const [account, after, generation] = [this.account(), this.overview()?.nextCursor ?? null, this.generation];
    if (!account || !after) return;
    void this.readOverview(generation, account, this.shop(), after);
  }

  protected firstShops() {
    const account = this.account();
    if (account) void this.readOverview(this.generation, account, this.shop(), null);
  }

  /** Appends the next fenced timeline page; a changed fence reauthorizes both sections. */
  protected more() {
    const [account, after, generation] = [this.account(), this.timelineNext(), this.generation];
    if (!account || !after) return;
    void this.readTimeline(generation, account, this.shop(), after);
  }

  protected rowLinks(item: TimelineItem): WorkflowLink[] {
    return timelineLinks(item, this.session.capabilities(), this.account(), this.overview()?.partitions ?? []);
  }

  protected shopName(id: string) {
    return this.overview()?.items.find(item => item.shopId === id)?.shopName ?? id;
  }

  protected restrictionsFor(item: ShopAccess) {
    return item.restrictions ?? [];
  }

  protected tradingKey(item: ShopAccess) {
    return `reporting.trading${item.trading}`;
  }

  private load(account: string | null, shop: string | null, retried = false) {
    this.retried = retried;
    const generation = ++this.generation;
    this.clear();
    const authenticated = this.session.state() === 'authenticated';
    this.outcome.set(!account ? 'missing' : !authenticated ? 'session' : this.mayRead() ? 'loading' : 'denied');
    if (!account || !this.mayRead()) return;
    this.timelineOutcome.set('loading');
    void this.readOverview(generation, account, shop, null);
    void this.readTimeline(generation, account, shop, null);
  }

  private async readOverview(generation: number, account: string, shop: string | null, after: string | null) {
    this.outcome.set('loading');
    const done = this.tasks.add();
    try {
      const result = await this.attempt(() => this.api.overview(account, shop, after));
      if (generation !== this.generation) return;
      if (result.ok) {
        if (!this.acceptAuthority(result.value.partitions)) return;
        this.overview.set(result.value);
        this.laterPage.set(after !== null);
        this.outcome.set('idle');
        if (this.timelineOutcome() === 'idle') this.retried = false;
      } else this.refuse(result.code, this.outcome);
    } finally {
      done();
    }
  }

  private async readTimeline(generation: number, account: string, shop: string | null, after: string | null) {
    this.timelineOutcome.set('loading');
    const done = this.tasks.add();
    try {
      const result = await this.attempt(() => this.api.timeline(account, shop, after));
      if (generation !== this.generation) return;
      if (result.ok) this.acceptTimeline(result.value, after !== null);
      else this.refuse(result.code, this.timelineOutcome);
    } finally {
      done();
    }
  }

  /** Held as a pending task by its caller, so stability waits for the rendered answer. */
  private async attempt<T>(read: () => Observable<T>): Promise<Attempt<T>> {
    this.pending++;
    try {
      return { ok: true, value: await firstValueFrom(read()) };
    } catch (error: unknown) {
      return { ok: false, code: error instanceof HttpErrorResponse ? error.status : 0 };
    } finally {
      this.pending--;
    }
  }

  private acceptTimeline(page: AccountTimeline, append: boolean) {
    if (!this.acceptAuthority(page.partitions)) return;
    this.items.set(append ? [...this.items(), ...page.items] : page.items);
    this.timelineNext.set(page.nextCursor);
    this.timelineOutcome.set('idle');
    if (this.outcome() === 'idle') this.retried = false;
  }

  private acceptAuthority(partitions: readonly string[]) {
    const key = [...partitions].sort().join('|');
    if (this.authority === null || key === this.authority) {
      this.authority = key;
      return true;
    }
    this.restart();
    return false;
  }

  private restart() {
    if (!this.retried) {
      this.load(this.account(), this.shop(), true);
      return;
    }
    this.generation++;
    this.clear();
    this.outcome.set('restart');
  }

  private refuse(code: number, target: { set(value: Outcome): void }) {
    if (code === 409) {
      this.restart();
      return;
    }
    const outcome: Outcome = code === 401 ? 'session' : code === 403 ? 'denied' : code === 404 ? 'missing'
      : 'unavailable';
    target.set(outcome);
    if (code === 401 || code === 403) {
      this.generation++;
      this.clear();
      this.outcome.set(outcome);
    }
  }

  private clear() {
    this.authority = null;
    this.overview.set(null);
    this.laterPage.set(false);
    this.items.set([]);
    this.timelineNext.set(null);
    this.timelineOutcome.set('idle');
  }
}
