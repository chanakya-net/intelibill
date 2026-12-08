import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { NotificationCenterService } from '../../notifications/notification-center.service';
import type { NotificationItem } from '../../notifications/notification.models';
import { NotificationBellComponent } from './notification-bell.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

function createSut(options: { unreadCount?: number; hasInProgress?: boolean } = {}) {
  const unreadCount = signal(options.unreadCount ?? 0);
  const hasInProgress = signal(options.hasInProgress ?? false);
  const center = {
    items: signal<readonly NotificationItem[]>([]),
    categories: signal([]),
    unreadCount,
    hasInProgress,
    loading: signal(false),
    errorKey: signal(''),
    refresh: vi.fn(),
    markAllAsRead: vi.fn(),
    markAsRead: vi.fn(),
    triggerAction: vi.fn(),
  };

  TestBed.configureTestingModule({
    imports: [
      NotificationBellComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': enIN },
        translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
        preloadLangs: true,
      }),
    ],
    providers: [{ provide: NotificationCenterService, useValue: center }],
  });

  const fixture = TestBed.createComponent(NotificationBellComponent);
  fixture.detectChanges();
  return { fixture, unreadCount, hasInProgress, center };
}

describe('NotificationBellComponent', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('renders bell trigger with unread count badge and accessible label', () => {
    const { fixture, unreadCount } = createSut({ unreadCount: 3 });
    const native = fixture.nativeElement as HTMLElement;
    const trigger = native.querySelector<HTMLButtonElement>('[data-testid="notifications-bell"]');

    expect(trigger).toBeTruthy();
    expect(trigger?.getAttribute('aria-label')).toContain('3');
    expect(native.querySelector('[data-testid="notifications-badge"]')?.textContent?.trim()).toBe('3');

    unreadCount.set(120);
    fixture.detectChanges();
    expect(native.querySelector('[data-testid="notifications-badge"]')?.textContent?.trim()).toBe('99+');
  });

  it('shows progress indicator dot when an export is running with zero unread count', () => {
    const { fixture } = createSut({ unreadCount: 0, hasInProgress: true });
    const native = fixture.nativeElement as HTMLElement;

    expect(native.querySelector('[data-testid="notifications-badge"]')).toBeNull();
    expect(native.querySelector('[data-testid="notifications-progress-dot"]')).toBeTruthy();
  });
});
