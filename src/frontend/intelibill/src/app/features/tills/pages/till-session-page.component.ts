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
  IbShortcutRegistryService,
  IbTagComponent,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowDownLeft,
  LucideArrowUpRight,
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
  LucideWallet,
} from '@lucide/angular';
import { firstValueFrom } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { sameOwner } from '../../../core/context/shop-scope';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService, operatingAccessErrorKey } from '../../billing/status/operating-access-hint.service';
import { TillSessionHistoryComponent } from '../components/till-session-history.component';
import { TillSessionLedgerComponent } from '../components/till-session-ledger.component';
import { TillSessionLedger } from '../services/till-session-ledger';
import { TillPendingActionsComponent } from '../components/till-pending-actions.component';
import { TillContextService } from '../services/till-context.service';
import { TillDraftService } from '../services/till-draft.service';
import { tillEvidenceLabel } from '../services/till-labels';
import type { Till, TillSession } from '../services/till.models';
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
    IbTagComponent,
    KeyValuePipe,
    LucideArrowDownLeft,
    LucideArrowUpRight,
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
    PageSkeletonComponent,
    RouterLink,
    TillPendingActionsComponent,
    TillSessionLedgerComponent,
    TillSessionHistoryComponent,
    TranslocoPipe,
  ],
  providers: [TillSessionLedger],
  templateUrl: './till-session-page.component.html',
  styleUrl: './till-session-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillSessionPageComponent {
  readonly ledger = inject(TillSessionLedger);
  readonly showDetails = signal(false);
  readonly emptyIcon = LucideWallet.icon;
  readonly evidenceLabel = tillEvidenceLabel;
  readonly context = inject(TillContextService);
  readonly access = inject(OperatingAccessHintService);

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
  readonly detail = this.ledger.detail;
  readonly error = signal('');
  readonly busy = signal(false);
  readonly initialLoading = signal(true);
  readonly pending = signal(0);
  readonly page = signal(1);
  readonly total = signal<number | null>(null);
  readonly setupPanel = signal<'open' | 'create' | null>(null);

  readonly openSessionCount = computed(
    () => this.history().filter((session) => session.state === 'Open').length,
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
      this.initialLoading.set(false);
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
      if (sessions.totalCount === 0) {
        this.page.set(1);
      }
      this.pending.set(actions.filter((x) => x.pending).length);
      this.cashierId ||= owner.userId;
      if (!sessions.items.some(session => session.id === this.ledger.selectedId())) {
        await this.inspect(sessions.items[0]?.id ?? '');
      } else {
        await this.ledger.refresh();
      }
    } catch {
      if (sameOwner(owner, this.context.owner())) {
        this.error.set('tills.loadError');
      }
    } finally {
      this.busy.set(false);
      this.initialLoading.set(false);
    }
  }

  async inspect(id: string): Promise<void> {
    if (this.ledger.selectedId() !== id) {
      this.countedCash = null;
      this.amount = 0;
      this.overrideReason = '';
      this.reason = '';
      this.finalizeOverdue = false;
      this.showDetails.set(false);
    }
    await this.ledger.select(id);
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
      // eslint-disable-next-line @typescript-eslint/no-non-null-assertion -- The session operation requires an active owner.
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

  onHistoryPageChange(nextPage: number): void {
    this.page.set(nextPage);
    void this.reload();
  }

  toggleSetupPanel(panel: 'open' | 'create'): void {
    this.setupPanel.update((current) => (current === panel ? null : panel));
  }

}
