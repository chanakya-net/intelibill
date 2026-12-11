import { HttpErrorResponse } from '@angular/common/http';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { AuditEventDto, ExportJobDto } from '@intelibill/api';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ApiErrorMessageService } from '../../../core/i18n/api-error-message.service';
import { LocaleFormattingService } from '../../../core/i18n/locale-formatting.service';
import { ExportJobsNotificationSource } from '../../../core/notifications/export-jobs-notification.source';
import { AuditFacade } from '../state/audit.facade';
import { EMPTY_AUDIT_FILTERS, type AuditActorOption, type AuditFilters } from '../state/audit.models';
import { AuditPageComponent } from './audit-page.component';

function makeEvent(overrides: Partial<AuditEventDto> = {}): AuditEventDto {
  return {
    v: 1,
    id: 'evt-1',
    shopId: 'shop-1',
    occurredAt: '2026-12-08T10:15:02.123Z',
    actor: { kind: 'User', userId: 'u-1', role: 'Owner', deviceId: null },
    action: 'Item.Updated',
    category: 'Change',
    entity: { type: 'Item', id: 'item-42' },
    traceId: 'trace-abc',
    changes: [
      { field: 'SalesPrice', from: '100.00', to: '90.00' },
      { field: 'Phone', changed: true },
    ],
    summary: { documentNumber: 'INV/26-27/0001' },
    context: { exportKind: 'Gstr1' },
    truncated: true,
    ...overrides,
  };
}

function makeAuditSearchJob(overrides: Partial<ExportJobDto> = {}): ExportJobDto {
  return {
    id: 'job-audit-1',
    shopId: 'shop-1',
    kind: 'AuditSearch',
    state: 'Completed',
    operationKey: 'op-1',
    parameters: {
      from: '2026-11-01T00:00:00.000Z',
      to: '2026-11-30T23:59:59.999Z',
    },
    requestedBy: 'u-1',
    createdAt: '2026-12-08T10:00:00.000Z',
    startedAt: '2026-12-08T10:00:01.000Z',
    completedAt: '2026-12-08T10:00:05.000Z',
    expiresAt: '2026-12-15T10:00:05.000Z',
    fileName: 'audit-search-nov.zip',
    contentType: 'application/zip',
    sizeBytes: 2048,
    contentSha256: 'abc',
    resultMetadata: null,
    errorCode: null,
    errorMessage: null,
    canDownload: true,
    ...overrides,
  };
}

function createSut(options: {
  items?: readonly AuditEventDto[];
  nextCursor?: string | null;
  windowExceeded?: boolean;
  jobs?: readonly ExportJobDto[];
} = {}) {
  const scope = signal<ShopScope | null>({ userId: 'u-1', shopId: 'shop-1', epoch: 1 });
  const filters = signal<AuditFilters>(EMPTY_AUDIT_FILTERS);
  const items = signal<readonly AuditEventDto[]>(options.items ?? [makeEvent()]);
  const nextCursor = signal<string | null>(options.nextCursor ?? null);
  const searchWindowDays = signal(7);
  const loading = signal(false);
  const loadingMore = signal(false);
  const errorKey = signal('');
  const windowExceeded = signal(options.windowExceeded ?? false);
  const actors = signal<readonly AuditActorOption[]>([
    { userId: 'u-1', displayName: 'Asha Rao', role: 'Owner' },
  ]);
  const selectedEventId = signal<string | null>(null);
  const jobs = signal<readonly ExportJobDto[]>(options.jobs ?? []);

  const facade = {
    filters,
    items,
    nextCursor,
    searchWindowDays,
    loading,
    loadingMore,
    errorKey,
    windowExceeded,
    actors,
    selectedEventId,
    selectedEvent: computed(() => items().find((item) => item.id === selectedEventId()) ?? null),
    actorNameMap: computed(() => new Map(actors().map((actor) => [actor.userId, actor.displayName]))),
    loadEvents: vi.fn((nextFilters: AuditFilters) => filters.set(nextFilters)),
    loadMore: vi.fn(),
    loadActors: vi.fn(),
    selectEvent: vi.fn((id: string | null) => selectedEventId.set(id)),
    clearError: vi.fn(),
  };

  const exportJobs = {
    jobs: jobs.asReadonly(),
    enqueue: vi.fn(() => of(makeAuditSearchJob({ state: 'Queued', canDownload: false }))),
    downloadJob: vi.fn(() => Promise.resolve()),
    retryJob: vi.fn(() => Promise.resolve()),
  };

  TestBed.configureTestingModule({
    imports: [
      AuditPageComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': {} },
        translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
      }),
    ],
    providers: [
      ApiErrorMessageService,
      { provide: ShopContextService, useValue: { scope } },
      { provide: AuditFacade, useValue: facade },
      { provide: ExportJobsNotificationSource, useValue: exportJobs },
      {
        provide: LocaleFormattingService,
        useValue: { formatInstant: (value: string) => value },
      },
    ],
  });

  const fixture = TestBed.createComponent(AuditPageComponent);
  fixture.detectChanges();

  return { fixture, facade, exportJobs, items, nextCursor, windowExceeded, jobs };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AuditPageComponent', () => {
  beforeEach(() => {
    vi.stubGlobal('ResizeObserver', class {
      observe(): void {}
      unobserve(): void {}
      disconnect(): void {}
    });
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    vi.clearAllMocks();
    vi.unstubAllGlobals();
  });

  it('loads actors and events on init and renders translated action, role, entity type and actor name', () => {
    const { fixture, facade } = createSut();

    expect(facade.loadActors).toHaveBeenCalledTimes(1);
    expect(facade.loadEvents).toHaveBeenCalledWith(EMPTY_AUDIT_FILTERS);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('audit.eventActions.Item_Updated');
    expect(text).toContain('Asha Rao');
    expect(text).toContain('audit.actorRoles.Owner');
    expect(text).toContain('audit.entityTypes.Item');
    expect(text).toContain('item-42');

    const actionCell = fixture.nativeElement.querySelector('.audit-table__action') as HTMLElement | null;
    expect(actionCell?.getAttribute('title')).toBe('Item.Updated');
  });

  it('provides editable comboboxes for the person, action and record type filters', () => {
    const { fixture } = createSut();
    const host = fixture.nativeElement as HTMLElement;
    const inputs = Array.from(host.querySelectorAll('app-audit-filter-bar input[role="combobox"]'));
    expect(inputs.map(input => input.id)).toEqual(['auditActor', 'auditAction', 'auditEntityType']);
    expect(inputs.every(input => input.getAttribute('aria-autocomplete') === 'list')).toBe(true);
  });

  it('keeps Details placeholder and right-aligned Actions column aligned on rows without summary or changes', () => {
    const bareEvent = makeEvent({
      id: 'evt-read',
      action: 'AuditLog.Viewed',
      category: 'Read',
      entity: { type: 'AuditLog', id: 'shop-1' },
      changes: undefined,
      summary: undefined,
    });
    const { fixture } = createSut({ items: [makeEvent(), bareEvent] });

    const rows = Array.from(
      fixture.nativeElement.querySelectorAll('.audit-table tbody tr') as NodeListOf<HTMLTableRowElement>,
    );
    expect(rows).toHaveLength(2);

    const bareRow = rows[1];
    expect(bareRow.querySelectorAll('td')).toHaveLength(7);
    expect(bareRow.querySelector('.audit-table__details')?.textContent?.trim()).toBe('—');
    expect(bareRow.querySelector('.audit-table__actions button')?.textContent).toContain(
      'audit.actions.viewDetails',
    );
  });

  it('falls back safely to raw codes when an unknown action or entity type arrives', () => {
    const customEvent = makeEvent({
      id: 'evt-custom',
      action: 'Custom.SomethingNew',
      entity: { type: 'CustomEntity', id: 'c-9' },
    });
    const { fixture } = createSut({ items: [customEvent] });

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Custom.SomethingNew');
    expect(text).toContain('CustomEntity');
    expect(text).toContain('c-9');
  });

  it('loads next page via facade when Load more is clicked', () => {
    const { fixture, facade } = createSut({ nextCursor: 'next-page-token' });

    const loadMoreButton = Array.from(
      fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>,
    ).find((btn) => btn.textContent?.includes('audit.actions.loadMore'));
    expect(loadMoreButton).toBeDefined();

    loadMoreButton?.click();
    expect(facade.loadMore).toHaveBeenCalledTimes(1);
  });

  it('shows window-exceeded guidance banner and opens older-range search dialog', () => {
    const { fixture } = createSut({ items: [], windowExceeded: true });

    const banner = fixture.nativeElement.querySelector('.audit-page__window-banner') as HTMLElement | null;
    expect(banner).not.toBeNull();
    expect(banner?.textContent).toContain('apiErrors.auditWindowExceeded');

    const cta = banner?.querySelector('button') as HTMLButtonElement | null;
    cta?.click();
    fixture.detectChanges();

    expect((fixture.componentInstance as unknown as { olderSearchOpen: () => boolean }).olderSearchOpen()).toBe(
      true,
    );
  });

  it('enqueues AuditSearch export job and surfaces Audit.SearchRangeTooLarge errors cleanly', () => {
    const { fixture, exportJobs } = createSut();
    const component = fixture.componentInstance as unknown as {
      startOlderSearch: (params: { from: string; to: string; action?: string }) => void;
      olderSearchOpen: () => boolean;
      olderSearchErrorKey: () => string;
    };

    component.startOlderSearch({
      from: '2026-10-01T00:00:00.000Z',
      to: '2026-10-31T23:59:59.999Z',
      action: 'Sale.Cancelled',
    });

    expect(exportJobs.enqueue).toHaveBeenCalledWith(
      expect.objectContaining({
        kind: 'AuditSearch',
        operationKey: expect.any(String),
        parameters: {
          from: '2026-10-01T00:00:00.000Z',
          to: '2026-10-31T23:59:59.999Z',
          action: 'Sale.Cancelled',
        },
      }),
    );
    expect(component.olderSearchOpen()).toBe(false);

    exportJobs.enqueue.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 400,
            error: { code: 'Audit.SearchRangeTooLarge' },
          }),
      ),
    );

    component.startOlderSearch({
      from: '2024-01-01T00:00:00.000Z',
      to: '2026-12-01T23:59:59.999Z',
    });
    expect(component.olderSearchErrorKey()).toBe('apiErrors.auditSearchRangeTooLarge');
  });

  it('surfaces completed AuditSearch jobs with a direct Download button', () => {
    const completedJob = makeAuditSearchJob();
    const { fixture, exportJobs } = createSut({ jobs: [completedJob] });

    const jobsSection = fixture.nativeElement.querySelector('.audit-jobs') as HTMLElement | null;
    expect(jobsSection).not.toBeNull();
    expect(jobsSection?.textContent).toContain('audit-search-nov.zip');

    const downloadBtn = jobsSection?.querySelector('button') as HTMLButtonElement | null;
    downloadBtn?.click();
    expect(exportJobs.downloadJob).toHaveBeenCalledWith(completedJob);
  });

  it('displays translated labels for selected actions and record types', () => {
    const { fixture, facade } = createSut();
    facade.filters.set({
      ...EMPTY_AUDIT_FILTERS,
      action: 'Sale.Recorded',
      entityType: 'BankAccount',
    });
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector<HTMLInputElement>('#auditAction')?.value).toBe('audit.eventActions.Sale_Recorded');
    expect(host.querySelector<HTMLInputElement>('#auditEntityType')?.value).toBe('audit.entityTypes.BankAccount');
  });

  it('translates summary preview values and skips raw UUIDs when readable summary values exist', () => {
    const expenseEvent = makeEvent({
      id: 'evt-exp',
      action: 'Expense.Recorded',
      category: 'Fact',
      entity: { type: 'Expense', id: 'exp-1' },
      changes: undefined,
      summary: {
        categoryId: '48757800-2e61-4f7f-ae45-4e868de7fd84',
        amount: '400',
        treatment: 'Operating',
      },
    });
    const { fixture } = createSut({ items: [expenseEvent] });

    const detailsText =
      fixture.nativeElement.querySelector('.audit-table__details')?.textContent ?? '';
    expect(detailsText).toContain('400');
    expect(detailsText).toContain('audit.fieldValues.Operating');
    expect(detailsText).not.toContain('48757800-2e61-4f7f-ae45-4e868de7fd84');
  });
});
