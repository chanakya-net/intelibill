import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import type { AuditEventDto } from '@intelibill/api';
import { IbButtonDirective, IbDialogComponent, IbTagComponent, type IbTagTone } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideAlertTriangle } from '@lucide/angular';

import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import {
  auditActionKey,
  auditActorKindKey,
  auditActorRoleKey,
  auditCategoryKey,
  auditCategoryTone,
  auditDetailFieldKey,
  auditEntityTypeKey,
} from '../state/audit-labels.util';

interface KeyValueEntry {
  readonly key: string;
  readonly labelKey: string;
  readonly value: string;
}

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

  protected readonly actionKey = computed(() => auditActionKey(this.event()?.action ?? ''));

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

  protected readonly actorFallbackKindKey = computed(() => {
    const current = this.event();
    if (!current || current.actor.userId || current.actor.deviceId) {
      return '';
    }
    return auditActorKindKey(current.actor.kind);
  });

  protected readonly actorKindKey = computed(() =>
    auditActorKindKey(this.event()?.actor.kind ?? ''),
  );

  protected readonly actorRoleKey = computed(() =>
    auditActorRoleKey(this.event()?.actor.role),
  );

  protected readonly categoryKey = computed(() =>
    auditCategoryKey(this.event()?.category ?? ''),
  );

  protected readonly entityTypeKey = computed(() =>
    auditEntityTypeKey(this.event()?.entity.type ?? ''),
  );

  protected readonly categoryTone = computed<IbTagTone>(() =>
    auditCategoryTone(this.event()?.category ?? ''),
  );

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
  return Object.entries(record).map(([key, value]) => ({
    key,
    labelKey: auditDetailFieldKey(key),
    value,
  }));
}
