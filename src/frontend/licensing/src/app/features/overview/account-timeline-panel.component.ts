import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy, Component, DestroyRef, PendingTasks, computed, effect, inject, input, output,
  signal, untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoDirective, TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { type Observable, firstValueFrom } from 'rxjs';
import { injectAdminLanguage } from '../../core/i18n/admin-languages';
import { formatIstExact } from '../accounts/account-status-api.service';
import { AdminSessionService } from '../auth/admin-session.service';
import { formatInr } from '../catalogue/catalogue-money';
import { formatUtcExact } from '../notifications/notification-preview-api.service';
import {
  type AccessOverview, AccessReportingApi, type AccountTimeline, type ShopAccess, type TimelineItem,
  reportingReaders,
} from './access-reporting-api.service';
import { type WorkflowLink, timelineLinks, workflowLinks } from './account-timeline-links';

type Attempt<T> = { ok: true; value: T } | { ok: false; code: number };
type Outcome = 'idle' | 'loading' | 'denied' | 'missing' | 'unavailable' | 'session' | 'restart';

/**
 * Reusable read-only account and shop access timeline panel.
 * Renders consistently in IST with exact UTC tooltips and preserves grant-scoped partitioning.
 */
@Component({
  selector: 'adm-account-timeline-panel',
  imports: [RouterLink, IbButtonDirective, TranslocoDirective, TranslocoPipe],
  templateUrl: './account-timeline-panel.component.html',
  styleUrls: ['./account-timeline-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:focus)': 'revalidate()', '(document:visibilitychange)': 'revalidate()' },
})
export class AccountTimelinePanelComponent {
  private readonly api = inject(AccessReportingApi);
  private readonly session = inject(AdminSessionService);
  private readonly tasks = inject(PendingTasks);
  private readonly transloco = inject(TranslocoService);
  protected readonly language = injectAdminLanguage();

  readonly account = input<string | null>(null);
  readonly shop = input<string | null>(null);
  readonly embedded = input(false);
  readonly shopSelected = output<string>();
  readonly shopCleared = output<void>();

  protected readonly mayRead = computed(
    () =>
      this.session.state() === 'authenticated' &&
      this.session.capabilities().some((grant) => (reportingReaders as readonly string[]).includes(grant)),
  );
  protected readonly overview = signal<AccessOverview | null>(null);
  protected readonly laterPage = signal(false);
  protected readonly items = signal<readonly TimelineItem[]>([]);
  protected readonly timelineNext = signal<string | null>(null);
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly timelineOutcome = signal<Outcome>('idle');
  protected readonly links = computed(() =>
    workflowLinks(this.overview(), this.session.capabilities(), this.account(), this.shop()),
  );
  protected readonly activeShopName = computed(() => {
    const id = this.shop();
    return id ? (this.overview()?.items.find((item) => item.shopId === id)?.shopName ?? id) : null;
  });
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

  protected readonly ist = (value: string | null) => formatIstExact(value, this.language());
  protected readonly utcTooltip = (value: string | null): string | null => {
    const formatted = formatUtcExact(value, this.language());
    if (!formatted) {
      return null;
    }
    this.language();
    return this.transloco.translate('reporting.utcTooltip', { utc: formatted });
  };
  protected readonly inr = formatInr;

  private generation = 0;
  private authority: string | null = null;
  private retried = false;
  private pending = 0;

  constructor() {
    effect(() => {
      const account = this.account();
      const shop = this.shop();
      this.session.adminId();
      this.session.sessionId();
      this.session.state();
      this.session.capabilities();
      this.mayRead();
      untracked(() => this.load(account, shop));
    });
    inject(DestroyRef).onDestroy(() => {
      this.generation++;
    });
  }

  protected retry(): void {
    this.load(this.account(), this.shop());
  }

  protected revalidate(): void {
    if (document.visibilityState !== 'visible' || this.pending > 0) {
      return;
    }
    if (this.outcome() === 'idle' && this.overview()) {
      this.retry();
    }
  }

  protected nextShops(): void {
    const account = this.account();
    const after = this.overview()?.nextCursor ?? null;
    if (account && after) {
      void this.readOverview(this.generation, account, this.shop(), after);
    }
  }

  protected firstShops(): void {
    const account = this.account();
    if (account) {
      void this.readOverview(this.generation, account, this.shop(), null);
    }
  }

  protected more(): void {
    const account = this.account();
    const after = this.timelineNext();
    if (account && after) {
      void this.readTimeline(this.generation, account, this.shop(), after);
    }
  }

  protected rowLinks(item: TimelineItem): WorkflowLink[] {
    return timelineLinks(item, this.session.capabilities(), this.account(), this.overview()?.partitions ?? []);
  }

  protected shopName(id: string): string {
    return this.overview()?.items.find((item) => item.shopId === id)?.shopName ?? id;
  }

  protected restrictionsFor(item: ShopAccess) {
    return item.restrictions ?? [];
  }

  protected tradingKey(item: ShopAccess): string {
    return `reporting.trading${item.trading}`;
  }

  private load(account: string | null, shop: string | null, retried = false): void {
    this.retried = retried;
    const generation = ++this.generation;
    this.clear();
    const authenticated = this.session.state() === 'authenticated';
    this.outcome.set(!account ? 'missing' : !authenticated ? 'session' : this.mayRead() ? 'loading' : 'denied');
    if (!account || !this.mayRead()) {
      return;
    }
    this.timelineOutcome.set('loading');
    void this.readOverview(generation, account, shop, null);
    void this.readTimeline(generation, account, shop, null);
  }

  private async readOverview(gen: number, account: string, shop: string | null, after: string | null): Promise<void> {
    this.outcome.set('loading');
    const done = this.tasks.add();
    try {
      const result = await this.attempt(() => this.api.overview(account, shop, after));
      if (gen !== this.generation) {
        return;
      }
      if (!result.ok) {
        this.refuse(result.code, this.outcome);
        return;
      }
      if (!this.acceptAuthority(result.value.partitions)) {
        return;
      }
      this.overview.set(result.value);
      this.laterPage.set(after !== null);
      this.outcome.set('idle');
      if (this.timelineOutcome() === 'idle') {
        this.retried = false;
      }
    } finally {
      done();
    }
  }

  private async readTimeline(gen: number, account: string, shop: string | null, after: string | null): Promise<void> {
    this.timelineOutcome.set('loading');
    const done = this.tasks.add();
    try {
      const result = await this.attempt(() => this.api.timeline(account, shop, after));
      if (gen !== this.generation) {
        return;
      }
      if (result.ok) {
        this.acceptTimeline(result.value, after !== null);
      } else {
        this.refuse(result.code, this.timelineOutcome);
      }
    } finally {
      done();
    }
  }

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

  private acceptTimeline(page: AccountTimeline, append: boolean): void {
    if (!this.acceptAuthority(page.partitions)) {
      return;
    }
    this.items.set(append ? [...this.items(), ...page.items] : page.items);
    this.timelineNext.set(page.nextCursor);
    this.timelineOutcome.set('idle');
    if (this.outcome() === 'idle') {
      this.retried = false;
    }
  }

  private acceptAuthority(partitions: readonly string[]): boolean {
    const key = [...partitions].sort().join('|');
    if (this.authority === null || key === this.authority) {
      this.authority = key;
      return true;
    }
    this.restart();
    return false;
  }

  private restart(): void {
    if (!this.retried) {
      this.load(this.account(), this.shop(), true);
      return;
    }
    this.generation++;
    this.clear();
    this.outcome.set('restart');
  }

  private refuse(code: number, target: { set(value: Outcome): void }): void {
    if (code === 409) {
      this.restart();
      return;
    }
    const outcome: Outcome =
      code === 401 ? 'session' : code === 403 ? 'denied' : code === 404 ? 'missing' : 'unavailable';
    target.set(outcome);
    if (code === 401 || code === 403) {
      this.generation++;
      this.clear();
      this.outcome.set(outcome);
    }
  }

  private clear(): void {
    this.authority = null;
    this.overview.set(null);
    this.laterPage.set(false);
    this.items.set([]);
    this.timelineNext.set(null);
    this.timelineOutcome.set('idle');
  }
}
