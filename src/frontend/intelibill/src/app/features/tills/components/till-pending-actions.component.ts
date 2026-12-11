import { CurrencyPipe, JsonPipe } from '@angular/common';
import {
  type OnChanges,
  type OnInit,
  type SimpleChanges,
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCircleCheck, LucideRotateCcw, LucideTriangleAlert } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';

import { sameOwner } from '../../../core/context/shop-scope';
import { OperatingAccessHintService, operatingAccessErrorKey } from '../../billing/status/operating-access-hint.service';
import { TillContextService } from '../services/till-context.service';
import { TillDraftService } from '../services/till-draft.service';
import type { PendingTillDraftRecord, TillDraftRecord } from '../services/till.models';
import { TillService } from '../services/till.service';

@Component({
  selector: 'app-till-pending-actions',
  standalone: true,
  imports: [
    CurrencyPipe,
    IbButtonDirective,
    IbErrorBannerComponent,
    JsonPipe,
    LucideCircleCheck,
    LucideRotateCcw,
    LucideTriangleAlert,
    TranslocoPipe,
  ],
  templateUrl: './till-pending-actions.component.html',
  styleUrl: './till-pending-actions.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillPendingActionsComponent implements OnChanges, OnInit {
  @Input() action = '';
  @Input() target = '';
  @Input() targets: readonly string[] | null = null;
  @Output() readonly lockedChange = new EventEmitter<boolean>();
  @Output() readonly pendingTargetsChange = new EventEmitter<readonly string[]>();
  @Output() readonly confirmed = new EventEmitter<void>();

  readonly records = signal<PendingTillDraftRecord[]>([]);
  readonly busy = signal(false);
  readonly error = signal(false);
  readonly errorMessage = signal('tills.unknown');
  readonly recovered = signal('');

  private refreshRevision = 0;
  private readonly drafts = inject(TillDraftService);
  private readonly api = inject(TillService);
  private readonly context = inject(TillContextService);
  private readonly access = inject(OperatingAccessHintService);

  constructor() {
    this.drafts
      .watch()
      .pipe(takeUntilDestroyed())
      .subscribe(() => void this.refresh());
  }

  actionLabel(r: PendingTillDraftRecord): string {
    const action = r.targetId.split(':')[0];
    if (action === 'cash-movement') {
      return r.pending.payload['direction'] === 1 ? 'tills.cashIn' : 'tills.cashOut';
    }
    const labelMap: Record<string, string> = {
      create: 'tills.create',
      open: 'tills.open',
      close: 'tills.countedClose',
      review: 'tills.review',
    };
    return labelMap[action] ?? `tills.sourceActions.${action}`;
  }

  amount(r: PendingTillDraftRecord): number | null {
    const p = r.pending.payload;
    const refund = p['refundTender'] as { appliedAmount?: number } | undefined;
    const settlement = p['settlementEvidence'] as
      | { tender?: { appliedAmount?: number } }
      | undefined;
    const value =
      p['amount'] ??
      p['countedCash'] ??
      p['openingFloat'] ??
      refund?.appliedAmount ??
      settlement?.tender?.appliedAmount;
    return typeof value === 'number' ? value : null;
  }

  sessionLabel(r: PendingTillDraftRecord): string {
    const till = r.pending.payload['till'] as { sessionId?: string } | undefined;
    const id = till?.sessionId ?? r.targetId.split(':')[1];
    const session = this.context.sessions().find((x) => x.id === id);
    return session ? `${session.tillName} · ${session.cashierName} · ${session.businessDate}` : id;
  }

  ngOnInit(): void {
    void this.refresh();
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (Object.values(changes).some((change) => !change.firstChange)) {
      void this.refresh();
    }
  }

  async refresh(): Promise<void> {
    const revision = ++this.refreshRevision;
    const owner = this.context.owner();
    if (!owner) {
      return;
    }
    try {
      const all = await this.drafts.list(owner);
      if (revision !== this.refreshRevision || !sameOwner(owner, this.context.owner())) {
        return;
      }
      const records = all.filter(
        (x): x is PendingTillDraftRecord =>
          !!x.pending &&
          (!this.targets || this.targets.includes(x.targetId.split(':')[1])) &&
          (!this.action ||
            x.targetId.startsWith(
              this.target ? `${this.action}:${this.target}:` : `${this.action}:`,
            )),
      );
      this.records.set(records);
      this.lockedChange.emit(records.length > 0);
      this.pendingTargetsChange.emit(records.map((record) => record.targetId.split(':')[1]));
    } catch {
      if (revision !== this.refreshRevision || !sameOwner(owner, this.context.owner())) {
        return;
      }
      this.error.set(true);
      this.lockedChange.emit(true);
      this.pendingTargetsChange.emit(this.targets ?? []);
    }
  }

  async retry(record: TillDraftRecord): Promise<void> {
    const owner = { userId: record.userId, shopId: record.shopId };
    if (!sameOwner(owner, this.context.owner()) || !record.pending) {
      return;
    }
    const [action, target, ...cycle] = record.targetId.split(':');
    const path = record.pending.payload['__requestPath'];
    if (typeof path !== 'string') {
      return;
    }
    const scope = this.access.scope();
    this.error.set(false);
    this.recovered.set('');
    this.busy.set(true);
    try {
      await firstValueFrom(
        this.api.execute(
          owner,
          action,
          target,
          cycle.join(':'),
          record.pending.payload,
          path,
          !['create', 'open', 'cash-movement', 'close', 'review'].includes(action),
          undefined,
          true,
        ),
      );
      if (sameOwner(owner, this.context.owner())) {
        await this.refresh();
        this.recovered.set(record.pending.operationKey);
        this.confirmed.emit();
      }
    } catch (error) {
      this.access.reportRefusal(error, scope);
      this.errorMessage.set(operatingAccessErrorKey(error) ?? 'tills.unknown');
      this.error.set(true);
    } finally {
      this.busy.set(false);
    }
  }
}
