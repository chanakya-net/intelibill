import { readVisibleFinancePages } from '../../core/live/visible-finance-pages';
import { injectFinanceUpdates } from '../../core/live/admin-finance-live';
import { injectRowDescriptors } from '../lookups/row-descriptors';
import { AdminRecordPickerComponent } from '../lookups/admin-record-picker.component';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  PendingTasks,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { IbButtonDirective, IbKbdComponent, IbShortcutRegistryService } from '@intelibill/ui';
import { TranslocoDirective, TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { ADMIN_NOTIFICATION_LANGUAGES, injectAdminLanguage } from '../../core/i18n/admin-languages';
import { AdminSessionService } from '../auth/admin-session.service';
import {
  type BillingMoneyReport,
  BillingMoneyReportApi,
  type MoneyFact,
  type MoneyFactKind,
  type MoneyReportFilter,
  formatPaiseText,
  formatUtcIn,
  moneyReportCurrencies,
} from './billing-money-report-api.service';

type Outcome = 'idle' | 'loading' | 'denied' | 'session' | 'invalid' | 'unavailable' | 'restart';
type View = 'All' | MoneyFactKind;
const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const day = /^\d{4}-\d{2}-\d{2}$/;
const istOffsetMs = 330 * 60_000;

/** Calendar day in India Standard Time for an instant, as `yyyy-mm-dd`. */
export function istDay(at: Date): string {
  return new Date(at.getTime() + istOffsetMs).toISOString().slice(0, 10);
}

/** Inclusive IST days → offset-qualified `[from, to)`: midnight IST on the first day to midnight after the last. */
export function istWindow(fromDay: string, toDay: string): { from: string; to: string } | null {
  if (!day.test(fromDay) || !day.test(toDay) || fromDay > toDay) return null;
  const next = new Date(`${toDay}T00:00:00Z`);
  next.setUTCDate(next.getUTCDate() + 1);
  return { from: `${fromDay}T00:00:00+05:30`, to: `${next.toISOString().slice(0, 10)}T00:00:00+05:30` };
}

/**
 * Billing-only provider money report. Verified money, uncertain refunds, unpaid orders and the conditional forecast
 * stay in separate sections; bank settlement is always shown as unavailable. One request generation per admin,
 * session, grants and filter: a late or stale page is dropped and every change clears the visible finance facts.
 * At most one continuation runs at a time, and it is accepted only for the cursor it continued.
 */
@Component({
  selector: 'adm-billing-money-report-page',
  imports: [AdminRecordPickerComponent, IbButtonDirective, IbKbdComponent, TranslocoDirective, TranslocoPipe],
  templateUrl: './billing-money-report-page.component.html',
  styleUrls: ['../form-page.css', './billing-money-report-page.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BillingMoneyReportPageComponent {
  private readonly updates = injectFinanceUpdates();
  private readonly api = inject(BillingMoneyReportApi);
  private readonly session = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly tasks = inject(PendingTasks);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly accountInputEl = viewChild<AdminRecordPickerComponent>('accountInputEl');

  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly currencies = moneyReportCurrencies;
  protected readonly views: readonly View[] = ['All', 'Receipt', 'Refund', 'Order'];
  protected readonly language = injectAdminLanguage();
  protected readonly fromDay = signal(istDay(new Date()).slice(0, 8) + '01');
  protected readonly toDay = signal(istDay(new Date()));
  protected readonly currency = signal<string>('INR');
  protected readonly account = signal('');
  protected readonly filter = signal<MoneyReportFilter | null>(null);
  protected readonly report = signal<BillingMoneyReport | null>(null);
  protected readonly items = signal<readonly MoneyFact[]>([]);
  protected readonly descriptor = injectRowDescriptors('money-report', this.items);
  protected readonly view = signal<View>('All');
  protected readonly outcome = signal<Outcome>('idle');
  protected readonly loadingMore = signal(false);
  protected readonly mayRead = computed(
    () => this.session.state() === 'authenticated' && this.session.capabilities().includes('billing') && !this.updates().denied,
  );
  private readonly authority = computed(() =>
    [
      this.session.adminId(),
      this.session.sessionId(),
      this.session.state(),
      this.session.capabilities().join(','),
      this.mayRead(),
    ].join('|'),
  );
  protected readonly visible = computed(() =>
    this.view() === 'All' ? this.items() : this.items().filter((item) => item.factKind === this.view()),
  );
  /** Nothing matches on the pages loaded so far, but later pages may still hold matching facts. */
  protected readonly partial = computed(() => this.visible().length === 0 && !!this.report()?.nextCursor);
  private generation = 0;

  constructor() {
    effect(() => {
      this.authority();
      untracked(() => this.load(this.filter() ?? this.draft()));
    });
    effect(() => {
      const event = this.updates();
      if (event.version && !event.denied) untracked(() => void this.refreshVisible());
    });
    this.shortcuts.registerMany(
      [
        {
          id: 'money-report-focus-account',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('moneyReport.account'),
          group: this.transloco.translate('moneyReport.title'),
          run: () => this.accountInputEl()?.focus(),
        },
        {
          id: 'money-report-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('moneyReport.apply'),
          group: this.transloco.translate('moneyReport.title'),
          run: () => this.retry(),
        },
      ],
      this.destroyRef,
    );
    this.destroyRef.onDestroy(() => this.generation++);
  }

  protected onLanguageChange(event: Event): void {
    this.transloco.setActiveLang((event.target as HTMLSelectElement).value);
  }

  protected setText(target: { set(value: string): void }, event: Event): void {
    target.set((event.target as HTMLInputElement | HTMLSelectElement).value);
  }

  /** Applying a filter discards every page read under the previous one. */
  protected apply(event: Event): void {
    event.preventDefault();
    this.load(this.draft());
  }

  protected retry(): void {
    this.load(this.filter() ?? this.draft());
  }

  protected more(): void {
    const [filter, after, generation] = [this.filter(), this.report()?.nextCursor ?? null, this.generation];
    if (!filter || !after || this.loadingMore()) return;
    this.loadingMore.set(true);
    void this.read(generation, filter, after);
  }

  protected statusKey(status: string): string {
    return `moneyReport.status.${status}`;
  }

  /** Booking time label: a confirmed refund is dated by its confirmation, any other refund by its request. */
  protected eventKey(item: MoneyFact): string {
    return item.factKind === 'Refund' && item.status === 'Confirmed'
      ? 'eventAt.RefundConfirmed'
      : `eventAt.${item.factKind}`;
  }

  protected paise(value: string): string {
    return formatPaiseText(value, this.language());
  }

  protected utc(value: string | null): string | null {
    return formatUtcIn(value, this.language());
  }

  private async refreshVisible(): Promise<void> {
    const filter = this.filter();
    if (!filter || !this.mayRead()) return;
    const generation = ++this.generation;
    const current = () => this.generation === generation && this.mayRead();
    this.loadingMore.set(false);
    try {
      const rows = await readVisibleFinancePages<BillingMoneyReport>(
        this.items().length, after => firstValueFrom(this.api.read(filter, after)), current,
      );
      if (rows && current()) {
        this.report.set(rows.page);
        this.items.set(rows.items);
        this.outcome.set('idle');
      }
    } catch (error: unknown) {
      if (current()) this.refuse(error instanceof HttpErrorResponse ? error.status : 0);
    }
  }

  private draft(): MoneyReportFilter | null {
    const window = istWindow(this.fromDay(), this.toDay());
    const account = this.account().trim().toLowerCase();
    if (!window || (account !== '' && !uuid.test(account))) return null;
    return { ...window, currency: this.currency(), accountId: account === '' ? null : account };
  }

  private load(filter: MoneyReportFilter | null): void {
    const generation = ++this.generation;
    this.clear();
    this.filter.set(filter);
    if (this.session.state() !== 'authenticated') this.outcome.set('session');
    else if (!this.mayRead()) this.outcome.set('denied');
    else if (!filter) this.outcome.set('invalid');
    else void this.read(generation, filter, null);
  }

  private async read(generation: number, filter: MoneyReportFilter, after: string | null): Promise<void> {
    if (!after) this.outcome.set('loading');
    const done = this.tasks.add();
    try {
      const page = await firstValueFrom(this.api.read(filter, after));
      if (generation !== this.generation || (this.report()?.nextCursor ?? null) !== after) return;
      this.report.set(page);
      this.items.set(after ? [...this.items(), ...page.items] : page.items);
      this.outcome.set('idle');
    } catch (error: unknown) {
      if (generation === this.generation) this.refuse(error instanceof HttpErrorResponse ? error.status : 0);
    } finally {
      if (after && generation === this.generation) this.loadingMore.set(false);
      done();
    }
  }

  private refuse(code: number): void {
    this.generation++;
    this.clear();
    this.outcome.set(
      code === 401
        ? 'session'
        : code === 403
          ? 'denied'
          : code === 400
            ? 'invalid'
            : code === 409
              ? 'restart'
              : 'unavailable',
    );
  }

  private clear(): void {
    this.report.set(null);
    this.items.set([]);
    this.loadingMore.set(false);
  }
}
