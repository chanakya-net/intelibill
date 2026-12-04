import { CurrencyPipe, DatePipe, KeyValuePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbKbdComponent,
  IbPaginationComponent,
  IbShortcutRegistryService,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowDownLeft,
  LucideArrowUpRight,
  LucideCalendar,
  LucideCheck,
  LucideCircleCheck,
  LucideClock,
  LucideHistory,
  LucideInfo,
  LucideLock,
  LucidePlus,
  LucidePrinter,
  LucideRefreshCw,
  LucideUnlock,
  LucideUser,
  LucideWallet,
} from '@lucide/angular';
import { firstValueFrom } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { sameOwner } from '../../../core/context/shop-scope';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import {
  OperatingAccessHintService,
  operatingAccessErrorKey,
} from '../../billing/status/operating-access-hint.service';
import { TillPendingActionsComponent } from '../components/till-pending-actions.component';
import { TillContextService } from '../services/till-context.service';
import { TillDraftService } from '../services/till-draft.service';
import { tillEvidenceLabel, tillPurposeLabel } from '../services/till-labels';
import { Till, TillSession, TillSessionDetail } from '../services/till.models';
import { TillService } from '../services/till.service';

@Component({
  selector: 'app-till-session-page',
  standalone: true,
  imports: [
    CurrencyPipe,
    DatePipe,
    DefinitionAccessNoticeComponent,
    FormsModule,
    IbButtonDirective,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbPaginationComponent,
    IbTagComponent,
    KeyValuePipe,
    LucideArrowDownLeft,
    LucideArrowUpRight,
    LucideCalendar,
    LucideCheck,
    LucideCircleCheck,
    LucideClock,
    LucideHistory,
    LucideInfo,
    LucideLock,
    LucidePlus,
    LucidePrinter,
    LucideRefreshCw,
    LucideUnlock,
    LucideUser,
    RouterLink,
    TillPendingActionsComponent,
    TranslocoPipe,
  ],
  templateUrl: './till-session-page.component.html',
  styleUrl: './till-session-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillSessionPageComponent {
  readonly purposeLabel = tillPurposeLabel;
  readonly evidenceLabel = tillEvidenceLabel;
  readonly context = inject(TillContextService);
  readonly access = inject(OperatingAccessHintService);
  readonly emptyIcon = LucideWallet.icon;

  private readonly api = inject(TillService);
  private readonly auth = inject(AuthService);
  private readonly drafts = inject(TillDraftService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  readonly manager = computed(() =>
    ['owner', 'manager'].includes(
      (
        this.auth.session()?.shops.find((x) => x.shopId === this.auth.session()?.activeShopId)
          ?.role ?? ''
      ).toLowerCase(),
    ),
  );

  readonly members = signal<
    { userId: string; firstName: string; lastName: string; email?: string | null; status: string }[]
  >([]);
  readonly tills = signal<Till[]>([]);
  readonly history = signal<TillSession[]>([]);
  readonly detail = signal<TillSessionDetail | null>(null);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly pending = signal(0);
  readonly page = signal(1);
  readonly total = signal(0);
  readonly statusFilter = signal<'all' | 'open' | 'review' | 'closed'>('all');
  readonly counterFilter = signal('');
  readonly setupPanel = signal<'open' | 'create' | null>(null);
  readonly auditTab = signal<'movements' | 'sources'>('movements');

  readonly counterNames = computed(() => {
    const names = new Set<string>();
    for (const till of this.tills()) {
      names.add(till.name);
    }
    for (const session of this.history()) {
      names.add(session.tillName);
    }
    return [...names].sort((a, b) => a.localeCompare(b));
  });

  readonly filteredHistory = computed(() => {
    const status = this.statusFilter();
    const counter = this.counterFilter();
    return this.history().filter((session) => {
      if (counter && session.tillName !== counter) {
        return false;
      }
      if (status === 'open') {
        return session.state === 'Open';
      }
      if (status === 'review') {
        return session.awaitingReview;
      }
      if (status === 'closed') {
        return session.state === 'Closed';
      }
      return true;
    });
  });

  readonly openSessionCount = computed(
    () => this.history().filter((session) => session.state === 'Open').length,
  );
  readonly reviewSessionCount = computed(
    () => this.history().filter((session) => session.awaitingReview).length,
  );

  name = '';
  tillId = '';
  cashierId = '';
  openingFloat: number | null = null;
  amount = 0;
  reason = '';
  countedCash: number | null = null;
  overrideReason = '';
  finalizeOverdue = false;

  constructor() {
    void this.reload();
    this.shortcuts.registerMany(
      [
        {
          id: 'tills-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('tills.refresh'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => !this.busy(),
          run: () => void this.reload(),
        },
      ],
      this.destroyRef,
    );
  }

  async reload(): Promise<void> {
    const owner = this.context.owner();
    if (!owner) {
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      await this.context.refresh();
      const [tills, sessions, actions, members] = await Promise.all([
        firstValueFrom(this.api.tills()),
        firstValueFrom(this.api.sessions(this.page())),
        this.drafts.list(owner),
        this.manager() ? firstValueFrom(this.api.members()) : Promise.resolve([]),
      ]);
      if (!sameOwner(owner, this.context.owner())) {
        return;
      }
      this.members.set(members.filter((x) => x.status === 'Active'));
      this.tills.set(tills);
      this.history.set(sessions.items);
      this.total.set(sessions.totalCount);
      this.pending.set(actions.filter((x) => x.pending).length);
      this.cashierId ||= owner.userId;
      if (!this.detail() && sessions.items.length > 0) {
        void this.inspect(sessions.items[0].id);
      }
    } catch {
      if (sameOwner(owner, this.context.owner())) {
        this.error.set('tills.loadError');
      }
    } finally {
      this.busy.set(false);
    }
  }

  async inspect(id: string, page = 1): Promise<void> {
    if (this.detail()?.session.id !== id) {
      this.countedCash = null;
      this.reason = '';
      this.finalizeOverdue = false;
      this.auditTab.set('movements');
    }
    const owner = this.context.owner();
    this.error.set('');
    try {
      const result = await firstValueFrom(this.api.detail(id, page));
      if (sameOwner(owner, this.context.owner())) {
        this.detail.set(result);
      }
    } catch {
      this.error.set('tills.loadError');
    }
  }

  async act(
    action: string,
    target: string,
    cycle: string,
    payload: Record<string, unknown>,
    path: string,
  ): Promise<void> {
    const owner = this.context.owner();
    if (!owner || this.busy()) {
      return;
    }
    if (['create', 'open', 'cash-movement'].includes(action) && this.access.blockingMessage()) {
      return;
    }
    const scope = this.access.scope();
    if (!navigator.onLine) {
      this.error.set('tills.onlineLifecycleRequired');
      return;
    }
    if (!this.context.enabled()) {
      this.error.set('tills.disabled');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.execute(owner, action, target, cycle, payload, path));
      if (!sameOwner(owner, this.context.owner())) {
        return;
      }
      if (action === 'open') {
        this.openingFloat = null;
      }
      if (action === 'cash-movement') {
        this.amount = 0;
        this.reason = '';
      }
      await this.reload();
      const id = this.detail()?.session.id;
      if (id) {
        await this.inspect(id);
      }
    } catch (error) {
      if (sameOwner(owner, this.context.owner())) {
        this.access.reportRefusal(error, scope);
        this.error.set(operatingAccessErrorKey(error) ?? 'tills.unknown');
      }
    } finally {
      this.busy.set(false);
    }
  }

  create(): void {
    if (!this.manager() || !this.name.trim()) {
      return;
    }
    void this.act(
      'create',
      this.context.owner()!.shopId,
      this.name.trim().toLowerCase(),
      { name: this.name.trim() },
      '/tills',
    );
  }

  open(): void {
    if (!this.tillId || !this.cashierId || this.openingFloat === null || this.openingFloat < 0) {
      return;
    }
    const previous = this.history().find((x) => x.tillId === this.tillId);
    void this.act(
      'open',
      this.tillId,
      previous?.id ?? crypto.randomUUID(),
      {
        cashierId: this.cashierId,
        openingFloat: this.openingFloat,
        overrideReason: this.overrideReason || null,
      },
      `/tills/${this.tillId}/sessions`,
    );
  }

  move(direction: 1 | -1): void {
    const s = this.detail()?.session;
    if (!s || this.overdue(s) || !this.canOperate(s) || this.amount <= 0 || !this.reason.trim()) {
      return;
    }
    void this.act(
      'cash-movement',
      s.id,
      String(s.version),
      {
        direction,
        amount: this.amount,
        reason: this.reason.trim(),
        expectedVersion: s.version,
        overrideReason: this.overrideReason || null,
      },
      `/tills/sessions/${s.id}/cash-movements`,
    );
  }

  close(): void {
    const s = this.detail()?.session;
    if (s && this.overdue(s) && (!this.manager() || !this.finalizeOverdue || !this.reason.trim())) {
      this.error.set('tills.overdueWarning');
      return;
    }
    if (
      !s ||
      this.countedCash === null ||
      this.countedCash < 0 ||
      (this.countedCash !== s.expectedCash && !this.reason.trim())
    ) {
      this.error.set('tills.varianceReason');
      return;
    }
    void this.act(
      'close',
      s.id,
      'close',
      {
        countedCash: this.countedCash,
        reason: this.reason.trim() || null,
        expectedVersion: s.version,
        overrideReason: this.overrideReason || null,
        finalizeOverdue: this.finalizeOverdue,
      },
      `/tills/sessions/${s.id}/close`,
    );
  }

  review(): void {
    const s = this.detail()?.session;
    if (!s || !this.manager() || !this.reason.trim()) {
      return;
    }
    void this.act(
      'review',
      s.id,
      'review',
      { reason: this.reason.trim(), expectedVersion: s.version },
      `/tills/sessions/${s.id}/review`,
    );
  }

  overdue(s: TillSession): boolean {
    const capability = this.context.capability();
    return !!capability && s.state === 'Open' && s.businessDate !== capability.businessDate;
  }

  canOperate(s: TillSession): boolean {
    return s.cashierId === this.context.owner()?.userId || this.manager();
  }

  changePage(delta: number): void {
    this.page.update((x) => Math.max(1, x + delta));
    void this.reload();
  }

  onHistoryPageChange(nextPage: number): void {
    this.page.set(nextPage);
    void this.reload();
  }

  toggleSetupPanel(panel: 'open' | 'create'): void {
    this.setupPanel.update((current) => (current === panel ? null : panel));
  }

  auditTotal(detail: TillSessionDetail): number {
    return Math.max(detail.movements.totalCount, detail.sources.totalCount);
  }
}
