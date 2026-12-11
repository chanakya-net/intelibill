import type { AuditEventDto } from '@intelibill/api';
import { describe, expect, it } from 'vitest';

import type { ShopScope } from '../../../core/context/shop-scope';
import { AuditActions } from './audit.actions';
import {
  EMPTY_AUDIT_FILTERS,
  buildAuditEventsQuery,
  buildAuditSearchParameters,
  isAuditWindowExceededError,
  isDateOutsideSearchWindow,
  isSearchRangeTooLarge,
  mergeAndSortAuditEvents,
} from './audit.models';
import { auditFeature, initialAuditState } from './audit.reducer';

function makeEvent(id: string, occurredAt: string, overrides: Partial<AuditEventDto> = {}): AuditEventDto {
  return {
    v: 1,
    id,
    shopId: 'shop-1',
    occurredAt,
    actor: { kind: 'User', userId: 'user-1', role: 'Owner', deviceId: null },
    action: 'Item.Updated',
    category: 'Change',
    entity: { type: 'Item', id: `item-${id}` },
    traceId: null,
    ...overrides,
  };
}

const SCOPE: ShopScope = { userId: 'user-1', shopId: 'shop-1', epoch: 1 };

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('auditFeature reducer and helpers', () => {
  it('replaces events on initial load and sorts descending by occurredAt', () => {
    const older = makeEvent('e-1', '2026-12-08T09:00:00.000Z');
    const newer = makeEvent('e-2', '2026-12-08T10:00:00.000Z');

    const loading = auditFeature.reducer(
      initialAuditState,
      AuditActions.loadEvents({
        requestId: 'req-1',
        scope: SCOPE,
        filters: EMPTY_AUDIT_FILTERS,
        append: false,
      }),
    );
    expect(loading.loading).toBe(true);
    expect(loading.loadingMore).toBe(false);

    const loaded = auditFeature.reducer(
      loading,
      AuditActions.loadEventsSucceeded({
        requestId: 'req-1',
        response: { items: [older, newer], nextCursor: 'cur-2', searchWindowDays: 7 },
        append: false,
      }),
    );
    expect(loaded.loading).toBe(false);
    expect(loaded.items.map((item) => item.id)).toEqual(['e-2', 'e-1']);
    expect(loaded.nextCursor).toBe('cur-2');
    expect(loaded.searchWindowDays).toBe(7);
  });

  it('merges appended pages by id, deduplicates overlap, and preserves descending occurredAt order', () => {
    const outboxLate = makeEvent('evt-100', '2026-12-08T10:00:01.000Z');
    const shippedEarlier = makeEvent('evt-101', '2026-12-08T10:00:02.000Z');
    const overlapDuplicate = makeEvent('evt-100', '2026-12-08T10:00:01.000Z');
    const olderTableRow = makeEvent('evt-099', '2026-12-08T09:59:59.000Z');

    const page1 = auditFeature.reducer(
      auditFeature.reducer(
        initialAuditState,
        AuditActions.loadEvents({
          requestId: 'req-1',
          scope: SCOPE,
          filters: EMPTY_AUDIT_FILTERS,
          append: false,
        }),
      ),
      AuditActions.loadEventsSucceeded({
        requestId: 'req-1',
        response: { items: [outboxLate], nextCursor: 'table-phase', searchWindowDays: 7 },
        append: false,
      }),
    );

    const loadingMore = auditFeature.reducer(
      page1,
      AuditActions.loadEvents({
        requestId: 'req-2',
        scope: SCOPE,
        filters: EMPTY_AUDIT_FILTERS,
        cursor: 'table-phase',
        append: true,
      }),
    );
    expect(loadingMore.loading).toBe(false);
    expect(loadingMore.loadingMore).toBe(true);
    expect(loadingMore.items).toHaveLength(1);

    const page2 = auditFeature.reducer(
      loadingMore,
      AuditActions.loadEventsSucceeded({
        requestId: 'req-2',
        response: {
          items: [shippedEarlier, overlapDuplicate, olderTableRow],
          nextCursor: null,
          searchWindowDays: 7,
        },
        append: true,
      }),
    );

    expect(page2.loadingMore).toBe(false);
    expect(page2.items.map((item) => item.id)).toEqual(['evt-101', 'evt-100', 'evt-099']);
    expect(page2.nextCursor).toBeNull();
  });

  it('ignores stale responses whose requestId does not match the active request', () => {
    const state = auditFeature.reducer(
      initialAuditState,
      AuditActions.loadEvents({
        requestId: 'req-new',
        scope: SCOPE,
        filters: EMPTY_AUDIT_FILTERS,
        append: false,
      }),
    );

    const ignored = auditFeature.reducer(
      state,
      AuditActions.loadEventsSucceeded({
        requestId: 'req-old',
        response: {
          items: [makeEvent('stale', '2026-12-08T08:00:00.000Z')],
          nextCursor: null,
          searchWindowDays: 7,
        },
        append: false,
      }),
    );
    expect(ignored).toBe(state);
  });

  it('tracks windowExceeded failures and allows clearing errors and selecting events', () => {
    const loading = auditFeature.reducer(
      initialAuditState,
      AuditActions.loadEvents({
        requestId: 'req-1',
        scope: SCOPE,
        filters: EMPTY_AUDIT_FILTERS,
        append: false,
      }),
    );

    const failed = auditFeature.reducer(
      loading,
      AuditActions.loadEventsFailed({
        requestId: 'req-1',
        errorKey: 'apiErrors.auditWindowExceeded',
        windowExceeded: true,
        append: false,
      }),
    );
    expect(failed.windowExceeded).toBe(true);
    expect(failed.errorKey).toBe('apiErrors.auditWindowExceeded');

    const cleared = auditFeature.reducer(failed, AuditActions.clearError());
    expect(cleared.windowExceeded).toBe(false);
    expect(cleared.errorKey).toBe('');

    const selected = auditFeature.reducer(cleared, AuditActions.selectEvent({ eventId: 'evt-1' }));
    expect(selected.selectedEventId).toBe('evt-1');
  });

  it('builds UTC query and older-search parameters and validates date windows', () => {
    const query = buildAuditEventsQuery(
      {
        fromDate: '2026-12-05',
        toDate: '2026-12-08',
        action: ' Sale.Cancelled ',
        entityType: ' Sale ',
        entityId: ' sale-1 ',
        actorUserId: ' user-1 ',
      },
      'cur-1',
      25,
    );
    expect(query.from).toMatch(/^\d{4}-\d{2}-\d{2}T.*Z$/);
    expect(query.to).toMatch(/^\d{4}-\d{2}-\d{2}T.*Z$/);
    expect(query.action).toBe('Sale.Cancelled');
    expect(query.entityType).toBe('Sale');
    expect(query.entityId).toBe('sale-1');
    expect(query.actorUserId).toBe('user-1');
    expect(query.cursor).toBe('cur-1');
    expect(query.limit).toBe(25);

    const searchParams = buildAuditSearchParameters({
      ...EMPTY_AUDIT_FILTERS,
      fromDate: '2026-01-01',
      toDate: '2026-03-01',
      action: 'Item.Updated',
    });
    expect(searchParams).toEqual({
      from: expect.stringMatching(/Z$/),
      to: expect.stringMatching(/Z$/),
      action: 'Item.Updated',
    });

    const now = new Date('2026-12-08T12:00:00.000Z');
    expect(isDateOutsideSearchWindow('2026-11-25', 7, now)).toBe(true);
    expect(isDateOutsideSearchWindow('2026-12-07', 7, now)).toBe(false);
    expect(isSearchRangeTooLarge('2025-01-01', '2026-06-01')).toBe(true);
    expect(isSearchRangeTooLarge('2026-01-01', '2026-12-31')).toBe(false);
    expect(isAuditWindowExceededError({ error: { code: 'Audit.WindowExceeded' } })).toBe(true);
    expect(isAuditWindowExceededError({ error: { title: 'Audit.WindowExceeded' } })).toBe(true);
    expect(isAuditWindowExceededError({ error: { code: 'Internal.Unexpected' } })).toBe(false);
  });

  it('keeps deterministic tie-break order when two events share occurredAt', () => {
    const merged = mergeAndSortAuditEvents(
      [makeEvent('a', '2026-12-08T10:00:00.000Z')],
      [makeEvent('b', '2026-12-08T10:00:00.000Z'), makeEvent('a', '2026-12-08T10:00:00.000Z')],
    );
    expect(merged.map((item) => item.id)).toEqual(['b', 'a']);
  });
});
