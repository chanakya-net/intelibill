import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { SESSION_PORT } from '@intelibill/api';
import { TranslocoPipe, TranslocoService } from '@ngneat/transloco';
import { ButtonDirective } from 'primeng/button';
import { type Subscription, map } from 'rxjs';
import { ADMIN_NOTIFICATION_LANGUAGES } from '../../core/i18n/admin-languages';
import { formatIstExact } from '../accounts/account-status-api.service';
import { formatUtcExact } from '../notifications/notification-preview-api.service';
import {
  type AccessOverview, AccessReportingApi, type AccountTimeline, type ShopAccess, type TimelineItem, reportingReaders,
} from './access-reporting-api.service';

type Outcome = 'idle' | 'loading' | 'denied' | 'missing' | 'unavailable' | 'session' | 'restart';
const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

export interface WorkflowLink {
  readonly key: string;
  readonly path: string;
  readonly query: Record<string, string>;
}

/**
 * Read-only account and shop access timeline. The server decides every section from the live grant; this page
 * keeps one request generation per admin, session, grants, account and shop, drops late answers and never writes.
 */
@Component({
  selector: 'adm-account-timeline-page',
  imports: [RouterLink, ButtonDirective, TranslocoPipe],
  templateUrl: './account-timeline-page.component.html',
  styleUrls: ['../form-page.css', './account-timeline-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class AccountTimelinePageComponent {
  private readonly api = inject(AccessReportingApi);
  private readonly session = inject(SESSION_PORT);
  private readonly transloco = inject(TranslocoService);
  private readonly route = inject(ActivatedRoute);
  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly language = signal(this.transloco.getActiveLang() || 'en-IN');
  private readonly params = toSignal(this.route.paramMap.pipe(map(value => value.get('accountId') ?? '')), { initialValue: '' });
  private readonly queries = toSignal(this.route.queryParamMap.pipe(map(value => value.get('shop') ?? '')), { initialValue: '' });
  protected readonly account = computed(() => uuid.test(this.params()) ? this.params().toLowerCase() : null);
  protected readonly shop = computed(() => uuid.test(this.queries()) ? this.queries().toLowerCase() : null);
  protected readonly mayRead = computed(() => this.session.state() === 'authenticated'
    && this.session.capabilities().some(grant => (reportingReaders as readonly string[]).includes(grant)));
  protected readonly overview = signal<AccessOverview | null>(null);
  protected readonly items = signal<readonly TimelineItem[]>([]);
  protected readonly timelineNext = signal<string | null>(null);
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly timelineOutcome = signal<Outcome>('idle');
  protected readonly links = computed(() => workflowLinks(this.overview(), this.session.capabilities(), this.account(), this.shop()));
  protected readonly utc = formatUtcExact;
  protected readonly ist = formatIstExact;
  private requests: Subscription[] = [];
  private generation = 0;

  constructor() {
    effect(() => {
      const scope = [this.session.state(), this.session.capabilities(), this.account(), this.shop(), this.mayRead()] as const;
      untracked(() => this.load(scope[2], scope[3], scope[4]));
    });
    inject(DestroyRef).onDestroy(() => this.cancel());
  }

  protected setLanguage(code: string) {
    this.language.set(code);
    this.transloco.setActiveLang(code);
  }

  protected retry() {
    this.load(this.account(), this.shop(), this.mayRead());
  }

  protected revalidate() {
    if (document.visibilityState !== 'visible' || this.requests.some(request => !request.closed)) return;
    if (this.outcome() === 'idle' && this.overview()) this.retry();
  }

  /** Appends the next fenced timeline page; a changed history asks for an explicit restart instead. */
  protected more() {
    const [account, after, generation] = [this.account(), this.timelineNext(), this.generation];
    if (!account || !after) return;
    this.timelineOutcome.set('loading');
    this.requests.push(this.api.timeline(account, this.shop(), after).subscribe({
      next: page => this.acceptTimeline(generation, page, true),
      error: (error: unknown) => this.refuse(generation, error, this.timelineOutcome),
    }));
  }

  protected payment(item: TimelineItem) {
    return paymentLink(item, this.session.capabilities(), this.account());
  }

  protected shopName(id: string) {
    return this.overview()?.items.find(item => item.shopId === id)?.shopName ?? id;
  }

  protected restrictionsFor(item: ShopAccess) {
    return item.restrictions ?? [];
  }

  private load(account: string | null, shop: string | null, allowed: boolean) {
    this.cancel();
    const generation = ++this.generation;
    this.overview.set(null);
    this.items.set([]);
    this.timelineNext.set(null);
    this.timelineOutcome.set('idle');
    this.outcome.set(account && allowed ? 'loading' : account ? 'denied' : 'missing');
    if (!account || !allowed) return;
    this.requests = [
      this.api.overview(account, shop).subscribe({
        next: overview => {
          if (generation !== this.generation) return;
          this.overview.set(overview);
          this.outcome.set('idle');
        },
        error: (error: unknown) => this.refuse(generation, error, this.outcome),
      }),
      this.api.timeline(account, shop, null).subscribe({
        next: page => this.acceptTimeline(generation, page, false),
        error: (error: unknown) => this.refuse(generation, error, this.timelineOutcome),
      }),
    ];
  }

  private acceptTimeline(generation: number, page: AccountTimeline, append: boolean) {
    if (generation !== this.generation) return;
    this.items.set(append ? [...this.items(), ...page.items] : page.items);
    this.timelineNext.set(page.nextCursor);
    this.timelineOutcome.set('idle');
  }

  private refuse(generation: number, error: unknown, target: { set(value: Outcome): void }) {
    if (generation !== this.generation) return;
    const code = error instanceof HttpErrorResponse ? error.status : 0;
    const outcome: Outcome = code === 401 ? 'session' : code === 403 ? 'denied' : code === 404 ? 'missing'
      : code === 409 ? 'restart' : 'unavailable';
    target.set(outcome);
    if (code === 401 || code === 403) {
      this.overview.set(null);
      this.items.set([]);
      this.outcome.set(outcome);
    }
  }

  private cancel() {
    for (const request of this.requests) request.unsubscribe();
    this.requests = [];
  }
}

/** Existing permission-checked destinations only; each still re-checks its own grant and recent MFA. */
export function workflowLinks(overview: AccessOverview | null, grants: readonly string[], account: string | null,
  shop: string | null): WorkflowLink[] {
  if (!overview || !account) return [];
  const has = (partition: string) => (overview.partitions as readonly string[]).includes(partition);
  const links: WorkflowLink[] = [];
  if (has('Restrictions') && grants.some(grant => grant === 'support' || grant === 'security-administrator'))
    links.push({ key: 'restrictions', path: '/restrictions', query: { account, ...(shop ? { shop } : {}) } });
  if (has('Closures') && grants.includes('licensing-manager'))
    links.push({ key: 'reopening', path: '/restrictions/reopening', query: { account } });
  links.push({ key: 'status', path: '/accounts', query: {} });
  return links;
}

/** A recorded payment opens the existing Billing payment review for that exact order. */
export function paymentLink(item: TimelineItem, grants: readonly string[], account: string | null): WorkflowLink | null {
  const order = item.commercial?.orderId;
  return order && account && grants.includes('billing')
    ? { key: 'payment', path: '/payments', query: { account, order } } : null;
}
