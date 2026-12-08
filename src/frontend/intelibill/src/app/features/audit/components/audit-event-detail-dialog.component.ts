import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import type { AuditEventDto } from '@intelibill/api';
import { IbButtonDirective, IbDialogComponent, IbTagComponent, type IbTagTone } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideAlertTriangle } from '@lucide/angular';

import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';

interface KeyValueEntry {
  readonly key: string;
  readonly value: string;
}

const KNOWN_CATEGORIES = new Set(['Change', 'Fact', 'Read', 'Access', 'Settings']);
const KNOWN_ACTOR_KINDS = new Set(['User', 'Device', 'Service', 'System']);

@Component({
  selector: 'app-audit-event-detail-dialog',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbDialogComponent,
    IbTagComponent,
    LocaleInstantPipe,
    LucideAlertTriangle,
    TranslocoPipe,
  ],
  templateUrl: './audit-event-detail-dialog.component.html',
  styleUrl: './audit-event-detail-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditEventDetailDialogComponent {
  readonly event = input<AuditEventDto | null>(null);
  readonly actorNameMap = input<ReadonlyMap<string, string>>(new Map());

  readonly closed = output<void>();

  protected readonly isOpen = computed(() => this.event() !== null);

  protected readonly actorDisplayName = computed(() => {
    const current = this.event();
    if (!current) {
      return '';
    }
    const userId = current.actor.userId;
    if (userId) {
      return this.actorNameMap().get(userId) ?? userId;
    }
    return current.actor.deviceId ?? current.actor.kind;
  });

  protected readonly actorKindKey = computed(() => {
    const kind = this.event()?.actor.kind ?? '';
    return KNOWN_ACTOR_KINDS.has(kind) ? `audit.actorKinds.${kind}` : '';
  });

  protected readonly categoryKey = computed(() => {
    const category = this.event()?.category ?? '';
    return KNOWN_CATEGORIES.has(category) ? `audit.categories.${category}` : '';
  });

  protected readonly categoryTone = computed<IbTagTone>(() => {
    switch (this.event()?.category) {
      case 'Fact':
        return 'success';
      case 'Read':
        return 'info';
      case 'Access':
        return 'warn';
      case 'Settings':
        return 'primary';
      default:
        return 'neutral';
    }
  });

  protected readonly changes = computed(() => this.event()?.changes ?? []);

  protected readonly summaryEntries = computed<readonly KeyValueEntry[]>(() =>
    toEntries(this.event()?.summary),
  );

  protected readonly contextEntries = computed<readonly KeyValueEntry[]>(() =>
    toEntries(this.event()?.context),
  );
}

function toEntries(record: Readonly<Record<string, string>> | undefined): readonly KeyValueEntry[] {
  if (!record) {
    return [];
  }
  return Object.entries(record).map(([key, value]) => ({ key, value }));
}
