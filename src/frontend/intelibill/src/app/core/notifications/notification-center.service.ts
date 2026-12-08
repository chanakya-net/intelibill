import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';

import { AuthService } from '../auth/auth.service';
import { ShopContextService } from '../context/shop-context.service';
import { ExportJobsNotificationSource } from './export-jobs-notification.source';
import {
  NOTIFICATION_SOURCES,
  type NotificationCategory,
  type NotificationItem,
  type NotificationSource,
} from './notification.models';

const SEEN_STORAGE_PREFIX = 'intelibill.notifications.seen.v1';
const MAX_SEEN_ENTRIES = 200;

export function notificationSeenKey(item: Pick<NotificationItem, 'id' | 'kind'>): string {
  return `${item.id}:${item.kind}`;
}

@Injectable({ providedIn: 'root' })
export class NotificationCenterService {
  private readonly auth = inject(AuthService);
  private readonly context = inject(ShopContextService);
  private readonly exportSource = inject(ExportJobsNotificationSource);
  private readonly extraSources = inject(NOTIFICATION_SOURCES, { optional: true }) ?? [];
  private readonly destroyRef = inject(DestroyRef);

  private readonly sources: readonly NotificationSource[] = [
    this.exportSource,
    ...this.extraSources.filter((source) => source !== this.exportSource),
  ];

  private readonly seenKeysSignal = signal<ReadonlySet<string>>(new Set());

  private readonly scopeStorageKey = computed(() => {
    const session = this.auth.session();
    if (!session?.activeShopId || this.context.transitioning() || this.context.dataRestricted()) {
      return null;
    }
    return `${SEEN_STORAGE_PREFIX}:${session.user.id}:${session.activeShopId}`;
  });

  readonly items = computed<readonly NotificationItem[]>(() => {
    const seen = this.seenKeysSignal();
    const merged: NotificationItem[] = [];
    for (const source of this.sources) {
      for (const item of source.items()) {
        merged.push({
          ...item,
          unread: !seen.has(notificationSeenKey(item)),
        });
      }
    }
    return merged.sort((left, right) => right.createdAt.localeCompare(left.createdAt));
  });

  readonly categories = computed<readonly NotificationCategory[]>(() => {
    const seen = new Set<NotificationCategory>();
    const ordered: NotificationCategory[] = [];
    for (const item of this.items()) {
      if (!seen.has(item.category)) {
        seen.add(item.category);
        ordered.push(item.category);
      }
    }
    return ordered;
  });

  readonly unreadCount = computed(() =>
    this.items().reduce((count, item) => count + (item.unread ? 1 : 0), 0),
  );

  readonly hasInProgress = computed(() => this.items().some((item) => item.inProgress === true));

  readonly loading = computed(() => this.sources.some((source) => source.loading()));

  readonly errorKey = computed(
    () => this.sources.map((source) => source.errorKey()).find((key) => key.length > 0) ?? '',
  );

  constructor() {
    effect(() => {
      const storageKey = this.scopeStorageKey();
      untracked(() => this.seenKeysSignal.set(readSeenKeys(storageKey)));
    });

    const releaseDetach = this.context.onDetach?.(() => {
      this.seenKeysSignal.set(new Set());
    });
    this.destroyRef.onDestroy(() => {
      releaseDetach?.();
      this.seenKeysSignal.set(new Set());
    });
  }

  refresh(): void {
    for (const source of this.sources) {
      source.refresh();
    }
  }

  markAsRead(item: NotificationItem): void {
    const key = notificationSeenKey(item);
    if (this.seenKeysSignal().has(key)) {
      return;
    }
    const next = new Set(this.seenKeysSignal());
    next.add(key);
    this.persistSeenKeys(next);
  }

  markAllAsRead(): void {
    const currentItems = this.items();
    if (currentItems.length === 0) {
      return;
    }
    const next = new Set(this.seenKeysSignal());
    for (const item of currentItems) {
      next.add(notificationSeenKey(item));
    }
    this.persistSeenKeys(next);
  }

  triggerAction(item: NotificationItem): void {
    this.markAsRead(item);
    const source = this.sources.find((candidate) => candidate.category === item.category);
    void source?.handleAction?.(item);
  }

  private persistSeenKeys(keys: Set<string>): void {
    const bounded = [...keys].slice(-MAX_SEEN_ENTRIES);
    const nextSet = new Set(bounded);
    this.seenKeysSignal.set(nextSet);
    const storageKey = this.scopeStorageKey();
    if (!storageKey) {
      return;
    }
    try {
      localStorage.setItem(storageKey, JSON.stringify(bounded));
    } catch {
      // Restricted browser storage keeps seen state in memory for this tab.
    }
  }
}

function readSeenKeys(storageKey: string | null): ReadonlySet<string> {
  if (!storageKey) {
    return new Set();
  }
  try {
    const raw = localStorage.getItem(storageKey);
    if (!raw) {
      return new Set();
    }
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) {
      return new Set();
    }
    return new Set(parsed.filter((entry): entry is string => typeof entry === 'string'));
  } catch {
    return new Set();
  }
}
