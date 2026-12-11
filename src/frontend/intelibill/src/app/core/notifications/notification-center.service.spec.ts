import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import type { AuthSession } from '../auth/auth.models';
import { AuthService } from '../auth/auth.service';
import { ShopContextService } from '../context/shop-context.service';
import { ExportJobsNotificationSource } from './export-jobs-notification.source';
import { NotificationCenterService } from './notification-center.service';
import {
  NOTIFICATION_SOURCES,
  type NotificationItem,
  type NotificationSource,
} from './notification.models';

function createItem(overrides: Partial<NotificationItem> = {}): NotificationItem {
  return {
    id: 'n-1',
    category: 'system',
    kind: 'system-info',
    tone: 'info',
    statusKey: 'notifications.export.status.Completed',
    titleKey: 'notifications.title',
    createdAt: '2026-12-08T10:00:00Z',
    unread: false,
    payload: {},
    ...overrides,
  } as NotificationItem;
}

function createSut() {
  const session = signal<AuthSession | null>({
    accessToken: 'tok',
    refreshToken: 'ref',
    accessTokenExpiresAt: '2099-01-01T00:00:00Z',
    refreshTokenExpiresAt: '2099-01-02T00:00:00Z',
    rememberMe: true,
    user: {
      id: 'user-1',
      email: 'owner@test.example',
      phoneNumber: null,
      firstName: 'Owner',
      lastName: 'Test',
      language: 'en-IN',
    },
    activeShopId: 'shop-1',
    shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null }],
  });
  const detachHooks: Array<() => void> = [];

  const exportItems = signal<readonly NotificationItem[]>([]);
  const systemItems = signal<readonly NotificationItem[]>([]);
  const exportSource: NotificationSource = {
    category: 'export',
    items: exportItems,
    loading: signal(false),
    errorKey: signal(''),
    refresh: vi.fn(),
    handleAction: vi.fn(),
  };
  const systemSource: NotificationSource = {
    category: 'system',
    items: systemItems,
    loading: signal(false),
    errorKey: signal(''),
    refresh: vi.fn(),
    handleAction: vi.fn(),
  };

  TestBed.configureTestingModule({
    providers: [
      NotificationCenterService,
      { provide: AuthService, useValue: { session } },
      {
        provide: ShopContextService,
        useValue: {
          transitioning: signal(false),
          dataRestricted: signal(false),
          onDetach: (hook: () => void) => {
            detachHooks.push(hook);
            return () => undefined;
          },
        },
      },
      { provide: ExportJobsNotificationSource, useValue: exportSource },
      { provide: NOTIFICATION_SOURCES, useValue: [systemSource] },
    ],
  });

  const center = TestBed.inject(NotificationCenterService);
  TestBed.flushEffects();

  return {
    center,
    exportItems,
    systemItems,
    exportSource,
    systemSource,
    triggerDetach: () => detachHooks.forEach((hook) => hook()),
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('NotificationCenterService', () => {
  let originalStorage: PropertyDescriptor | undefined;

  beforeEach(() => {
    originalStorage = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
    const store = new Map<string, string>();
    Object.defineProperty(globalThis, 'localStorage', {
      configurable: true,
      value: {
        get length() {
          return store.size;
        },
        clear: () => store.clear(),
        getItem: (key: string) => store.get(key) ?? null,
        key: (index: number) => [...store.keys()][index] ?? null,
        removeItem: (key: string) => void store.delete(key),
        setItem: (key: string, value: string) => void store.set(key, value),
      } satisfies Storage,
    });
  });

  afterEach(() => {
    if (originalStorage) {
      Object.defineProperty(globalThis, 'localStorage', originalStorage);
    } else {
      delete (globalThis as { localStorage?: Storage }).localStorage;
    }
    TestBed.resetTestingModule();
    vi.clearAllMocks();
  });

  it('merges multiple sources sorted newest first and tracks categories', () => {
    const { center, exportItems, systemItems } = createSut();

    exportItems.set([
      createItem({ id: 'exp-1', category: 'export', kind: 'export-queued', createdAt: '2026-12-08T10:00:00Z', inProgress: true }),
    ]);
    systemItems.set([
      createItem({ id: 'sys-1', category: 'system', kind: 'system-info', createdAt: '2026-12-08T10:05:00Z' }),
    ]);

    expect(center.items().map((i) => i.id)).toEqual(['sys-1', 'exp-1']);
    expect(center.categories()).toEqual(['system', 'export']);
    expect(center.unreadCount()).toBe(2);
    expect(center.hasInProgress()).toBe(true);
  });

  it('persists per-user/per-shop seen keys and re-badges when a job transitions to ready', () => {
    const { center, exportItems } = createSut();
    const queued = createItem({
      id: 'job-1',
      category: 'export',
      kind: 'export-queued',
      createdAt: '2026-12-08T10:00:00Z',
    });
    exportItems.set([queued]);

    center.markAllAsRead();
    expect(center.unreadCount()).toBe(0);
    expect(localStorage.getItem('intelibill.notifications.seen.v1:user-1:shop-1')).toContain(
      'job-1:export-queued',
    );

    exportItems.set([
      createItem({
        id: 'job-1',
        category: 'export',
        kind: 'export-ready',
        createdAt: '2026-12-08T10:01:00Z',
      }),
    ]);
    expect(center.unreadCount()).toBe(1);
  });

  it('marks item read and delegates action to matching source, and clears seen memory on detach', () => {
    const { center, exportItems, exportSource, systemSource, triggerDetach } = createSut();
    const ready = createItem({
      id: 'job-2',
      category: 'export',
      kind: 'export-ready',
      action: { kind: 'download', labelKey: 'notifications.actions.download' },
    });
    exportItems.set([ready]);

    center.triggerAction(center.items()[0]);
    expect(center.unreadCount()).toBe(0);
    expect(exportSource.handleAction).toHaveBeenCalledTimes(1);

    center.refresh();
    expect(exportSource.refresh).toHaveBeenCalledTimes(1);
    expect(systemSource.refresh).toHaveBeenCalledTimes(1);

    triggerDetach();
    expect(center.unreadCount()).toBe(1);
  });
});
