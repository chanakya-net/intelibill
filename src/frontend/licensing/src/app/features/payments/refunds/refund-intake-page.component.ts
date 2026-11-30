import { readVisibleFinancePages } from '../../../core/live/visible-finance-pages';
import { injectFinanceUpdates } from '../../../core/live/admin-finance-live';
import { TranslocoPipe } from '@jsverse/transloco';
import { injectRowDescriptors } from '../../lookups/row-descriptors';
import { AdminRecordPickerComponent } from '../../lookups/admin-record-picker.component';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { IbButtonDirective } from '@intelibill/ui';
import { LucideArrowLeft, LucideRefreshCw } from '@lucide/angular';
import { formatIstExact } from '../../accounts/account-status-api.service';
import { AdminSessionService } from '../../auth/admin-session.service';
import {
  accessDispositionLabel, approvedAmountLabel, canonicalAccountId, refundOutcomeMeta,
  RefundIntakeApi, type RefundIntakeItem, type RefundIntakePage,
} from './refund-intake-api.service';

@Component({
  selector: 'adm-refund-intake-page',
  imports: [TranslocoPipe, AdminRecordPickerComponent, IbButtonDirective, LucideArrowLeft, LucideRefreshCw, RouterLink],
  templateUrl: './refund-intake-page.component.html',
  styleUrl: '../../form-page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RefundIntakePageComponent {
  private readonly updates = injectFinanceUpdates();
  private readonly api = inject(RefundIntakeApi);
  private readonly session = inject(AdminSessionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly params = toSignal(this.route.queryParamMap);

  protected readonly account = computed(() => canonicalAccountId(this.params()?.get('account') ?? '') ?? '');
  protected readonly allowed = computed(() => this.session.capabilities().includes('billing') && !this.updates().denied);
  protected readonly items = signal<readonly RefundIntakeItem[]>([]);
  protected readonly descriptor = injectRowDescriptors('refund', this.items);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly instant = formatIstExact;
  protected readonly money = (paise: number) =>
    new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' }).format(paise / 100);
  private generation = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.generation++; });
    effect(() => {
      this.account();
      this.session.adminId();
      this.session.sessionId();
      this.allowed();
      untracked(() => this.restore());
    });
    effect(() => {
      const event = this.updates();
      if (event.version && !event.denied) untracked(() => void this.refreshVisible());
    });
  }

  private async refreshVisible(): Promise<void> {
    const account = this.account(), session = this.session.sessionId(), actor = this.session.adminId();
    if (!account || !session || !actor || !this.allowed()) return;
    const generation = ++this.generation;
    const current = () => generation === this.generation && session === this.session.sessionId() &&
      actor === this.session.adminId() && account === this.account() && this.allowed();
    try {
      const rows = await readVisibleFinancePages<RefundIntakePage>(
        this.items().length, after => this.api.list(account, session, after ?? undefined), current,
      );
      if (rows && current()) {
        this.items.set(rows.items);
        this.nextCursor.set(rows.page.nextCursor);
        this.loaded.set(true);
        this.error.set('');
      }
    } catch {
      if (current()) {
        this.items.set([]);
        this.nextCursor.set(null);
        this.error.set('Could not load refund requests for this billing account.');
      }
    } finally {
      if (current()) this.busy.set(false);
    }
  }

  protected readonly outcomeLabel = (item: RefundIntakeItem) => refundOutcomeMeta(item).label;
  protected readonly outcomeDetail = (item: RefundIntakeItem) => refundOutcomeMeta(item).detail;
  protected readonly approvedLabel = (item: RefundIntakeItem) => approvedAmountLabel(item);
  protected readonly accessLabel = (disposition: RefundIntakeItem['accessDisposition']) => accessDispositionLabel(disposition);

  protected search(account: string) {
    const canonical = canonicalAccountId(account);
    if (!canonical) {
      this.error.set('Enter a valid billing account ID.');
      return;
    }
    this.error.set('');
    void this.router.navigate([], { relativeTo: this.route, queryParams: { account: canonical } });
  }

  protected loadMore() {
    const cursor = this.nextCursor();
    if (!cursor || this.busy()) return;
    void this.fetchPage(cursor, true);
  }

  protected refresh() {
    this.restore();
  }

  private restore() {
    this.generation++;
    this.items.set([]);
    this.nextCursor.set(null);
    this.loaded.set(false);
    this.busy.set(false);
    this.error.set('');
    if (!this.allowed() || !this.account()) return;
    void this.fetchPage(undefined, false);
  }

  private async fetchPage(after: string | undefined, append: boolean) {
    const admin = this.session.adminId();
    const session = this.session.sessionId();
    const account = this.account();
    if (!admin || !session || !this.allowed() || !account) return;
    const generation = this.generation;
    const current = () => generation === this.generation && this.allowed() &&
      this.account() === account && this.session.adminId() === admin && this.session.sessionId() === session;
    this.busy.set(true);
    this.error.set('');
    try {
      const page = await this.api.list(account, session, after);
      if (!current()) return;
      this.items.set(append ? [...this.items(), ...page.items] : page.items);
      this.nextCursor.set(page.nextCursor);
      this.loaded.set(true);
    } catch {
      if (current()) this.error.set('Could not load refund requests for this billing account.');
    } finally {
      if (current()) this.busy.set(false);
    }
  }
}
