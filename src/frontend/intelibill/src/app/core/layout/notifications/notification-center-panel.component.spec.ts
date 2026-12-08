import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { LocalizationService } from '../../i18n/localization.service';
import type { NotificationItem } from '../../notifications/notification.models';
import { NotificationCenterPanelComponent } from './notification-center-panel.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const READY_ITEM: NotificationItem = {
  id: 'job-ready-1',
  category: 'export',
  kind: 'export-ready',
  tone: 'success',
  statusKey: 'notifications.export.status.Completed',
  titleKey: 'notifications.export.kinds.Sales',
  detailKey: 'notifications.export.detail.readyFile',
  detailParams: { fileName: 'sales-2026-12.xlsx' },
  fileName: 'sales-2026-12.xlsx',
  createdAt: '2026-12-08T10:00:00Z',
  unread: true,
  action: { kind: 'download', labelKey: 'notifications.actions.download' },
  payload: {
    id: 'job-ready-1',
    shopId: 'shop-1',
    kind: 'Sales',
    state: 'Completed',
    operationKey: 'op-1',
    parameters: {},
    requestedBy: 'user-1',
    createdAt: '2026-12-08T10:00:00Z',
    startedAt: '2026-12-08T10:00:01Z',
    completedAt: '2026-12-08T10:00:02Z',
    expiresAt: '2026-12-09T10:00:02Z',
    fileName: 'sales-2026-12.xlsx',
    contentType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    sizeBytes: 2048,
    contentSha256: 'abc',
    resultMetadata: null,
    errorCode: null,
    errorMessage: null,
    canDownload: true,
  },
};

function createSut(items: readonly NotificationItem[] = []) {
  TestBed.configureTestingModule({
    imports: [
      NotificationCenterPanelComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': enIN },
        translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
        preloadLangs: true,
      }),
    ],
    providers: [{ provide: LocalizationService, useValue: { currentLanguage: () => 'en-IN' } }],
  });

  const fixture = TestBed.createComponent(NotificationCenterPanelComponent);
  fixture.componentRef.setInput('items', items);
  fixture.componentRef.setInput('unreadCount', items.filter((item) => item.unread).length);
  fixture.detectChanges();
  return fixture;
}

describe('NotificationCenterPanelComponent', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('renders empty state when there are no notifications', () => {
    const fixture = createSut([]);
    const native = fixture.nativeElement as HTMLElement;

    expect(native.querySelector('[data-testid="notifications-empty"]')).toBeTruthy();
    expect(native.textContent).toContain('You are all caught up');
  });

  it('renders ready export notification and emits download and markAllRead events', () => {
    const fixture = createSut([READY_ITEM]);
    const component = fixture.componentInstance;
    const native = fixture.nativeElement as HTMLElement;

    const actionSpy = vi.fn();
    const markAllSpy = vi.fn();
    component.actionTriggered.subscribe(actionSpy);
    component.markAllReadRequested.subscribe(markAllSpy);

    expect(native.textContent).toContain('Sales export');
    expect(native.textContent).toContain('sales-2026-12.xlsx');

    native.querySelector<HTMLButtonElement>('[data-testid="notification-action-download"]')?.click();
    expect(actionSpy).toHaveBeenCalledWith(READY_ITEM);

    native.querySelector<HTMLButtonElement>('[data-testid="notifications-mark-all-read"]')?.click();
    expect(markAllSpy).toHaveBeenCalledTimes(1);
  });
});
