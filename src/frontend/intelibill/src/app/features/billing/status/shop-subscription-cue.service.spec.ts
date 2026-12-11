import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { ShopUpdatesSignalRService } from '../../../core/services/shop-updates-signalr.service';
import { ShopSubscriptionCueService } from './shop-subscription-cue.service';
import type { ShopSubscriptionStatus } from './subscription-status.models';
import { StatusReadError, SubscriptionStatusService } from './subscription-status.service';

const shopA = '11111111-1111-4111-8111-111111111111';
const shopB = '22222222-2222-4222-8222-222222222222';

function makeStatus(shopId: string, overrides: Partial<ShopSubscriptionStatus> = {}): ShopSubscriptionStatus {
  return {
    schemaVersion: 1,
    shopId,
    evaluatedAt: '2026-12-01T06:00:00Z',
    state: 'PendingActivation',
    term: null,
    accountId: null,
    observeOnly: true,
    entitlementSynchronization: 'NotAvailable',
    paymentVerification: 'NotAvailable',
    ...overrides,
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ShopSubscriptionCueService', () => {
  afterEach(() => TestBed.resetTestingModule());

  function createSut(statusImpl: (shopId: string) => ReturnType<SubscriptionStatusService['shop']>) {
    const session = signal<{ user: { id: string }; activeShopId: string | null } | null>({
      user: { id: 'u1' },
      activeShopId: shopA,
    });
    const transitioning = signal(false);
    const dataRestricted = signal(false);
    const authorityChanged$ = new Subject<void>();

    TestBed.configureTestingModule({
      providers: [
        ShopSubscriptionCueService,
        { provide: AuthService, useValue: { session } },
        { provide: ShopContextService, useValue: { transitioning, dataRestricted } },
        { provide: ShopUpdatesSignalRService, useValue: { authorityChanged$ } },
        { provide: SubscriptionStatusService, useValue: { shop: vi.fn(statusImpl) } },
      ],
    });

    const service = TestBed.inject(ShopSubscriptionCueService);
    TestBed.flushEffects();
    return { service, session, transitioning, dataRestricted, authorityChanged$ };
  }

  it('signals inactive cue when shop has no active trial or plan', () => {
    const { service } = createSut((id) => of(makeStatus(id, { state: 'PendingActivation', term: null })));

    expect(service.cueKind()).toBe('inactive');
    expect(service.needsAttention()).toBe(true);
  });

  it('signals expired cue when shop subscription has ended', () => {
    const { service } = createSut((id) => of(makeStatus(id, { state: 'Expired' })));

    expect(service.cueKind()).toBe('expired');
    expect(service.needsAttention()).toBe(true);
  });

  it('stays hidden when a trial or paid subscription is active', () => {
    const { service } = createSut((id) =>
      of(
        makeStatus(id, {
          state: 'Active',
          term: {
            termId: 't1',
            state: 'Active',
            evidenceState: 'Complete',
            basis: 'Trial',
            billingPeriod: null,
            timeZone: 'Asia/Kolkata',
            startsAt: '2026-12-01T00:00:00Z',
            paidThrough: '2026-12-15T00:00:00Z',
            graceEndsAt: null,
            accessEndsAt: '2026-12-15T00:00:00Z',
            nextDeadline: '2026-12-15T00:00:00Z',
            nextPeriodEndsAt: null,
            coverageMode: 'Independent',
            purchasedCapacity: 1,
            memberAllowance: 2,
            sourceReference: null,
            developmentFixture: false,
            commercial: null,
          },
        }),
      ),
    );

    expect(service.cueKind()).toBe('none');
    expect(service.needsAttention()).toBe(false);
  });

  it('stays silent on verification outages and clears immediately when active status is synced', () => {
    const { service } = createSut(() => throwError(() => new StatusReadError('unavailable')));
    expect(service.cueKind()).toBe('none');

    service.syncFromStatus(makeStatus(shopA, { state: 'PendingActivation', term: null }));
    expect(service.cueKind()).toBe('inactive');

    service.syncFromStatus(makeStatus(shopB, { state: 'Expired' }));
    expect(service.cueKind()).toBe('inactive');
  });
});
