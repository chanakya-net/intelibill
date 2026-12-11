import { TestBed } from '@angular/core/testing';
import { Store } from '@ngrx/store';
import { describe, expect, it, vi, beforeEach } from 'vitest';

import { stubMemoryStorage } from '../../features/billing/billing.test-utils';
import { AppReloadService } from '../services/app-reload.service';
import { ShopContextActions, scopeResetMetaReducer } from './shop-context.actions';
import { RESTART_SAVE_WAIT_MS, ShopContextService } from './shop-context.service';
import type { ScopeChange } from './shop-scope';
import { shopRestrictionConfirmationKey, shopRestrictionKey } from './shop-scope';
import { requiredValue } from '../../../../tests/helpers/required-value';

const A = { userId: 'user-1', shopId: 'shop-a' };
const B = { userId: 'user-1', shopId: 'shop-b' };

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ShopContextService', () => {
  const appReload = { restartAtAppRoot: vi.fn<AppReloadService['restartAtAppRoot']>() };
  const store = { dispatch: vi.fn() };

  beforeEach(() => {
    appReload.restartAtAppRoot.mockReset();
    store.dispatch.mockReset();
    TestBed.configureTestingModule({
      providers: [
        { provide: AppReloadService, useValue: appReload },
        { provide: Store, useValue: store },
      ],
    });
  });

  function create(initial: typeof A | null = A): ShopContextService {
    const service = TestBed.inject(ShopContextService);
    service.initialize(initial);
    return service;
  }

  it('invalidates the same owner once per observed access change and rejects stale decisions', () => {
    const service = create({ ...A, shopId: 'restricted-shop' });
    const initial = requiredValue(service.scope());
    const detach = vi.fn();
    service.onDetach(detach);

    expect(service.setDataRestricted(initial, true)).toBe(true);
    const restricted = requiredValue(service.scope());
    expect(service.dataRestricted()).toBe(true);
    expect(service.isCurrent(initial)).toBe(true);
    expect(service.setDataRestricted(restricted, true)).toBe(false);
    expect(service.setDataRestricted(initial, false)).toBe(false);
    expect(service.setDataRestricted(restricted, false)).toBe(true);
    expect(service.epoch()).toBe(2);
    expect(detach).toHaveBeenCalledTimes(2);
    expect(appReload.restartAtAppRoot).not.toHaveBeenCalled();
  });

  it('keeps newer shared denial evidence and waits for local confirmation of release', () => {
    const owner = { ...A, shopId: 'shared-restriction' };
    const marker = shopRestrictionKey(owner);
    const storage = stubMemoryStorage();
    try {
      const service = create(owner);
      service.setDataRestricted(requiredValue(service.scope()), true);
      const oldRead = service.observeDataAuthority(requiredValue(service.scope()));

      // A sibling received a newer denial. Its storage event has not reached this tab yet.
      storage.set(marker, 'newer-denial');
      oldRead(false);
      expect(service.dataRestricted()).toBe(true);
      expect(storage.get(marker)).toBe('newer-denial');

      service.applyRestrictionNotice(requiredValue(service.scope()));
      const beforeRemoval = service.observeDataAuthority(requiredValue(service.scope()));
      storage.delete(marker);
      beforeRemoval(false);
      expect(service.dataRestricted()).toBe(true);

      service.observeDataAuthority(requiredValue(service.scope()))(false);
      expect(service.dataRestricted()).toBe(false);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('confirms only the observed marker when a sibling denial races release', () => {
    const owner = { ...A, shopId: 'release-race' };
    const marker = shopRestrictionKey(owner);
    const confirmation = shopRestrictionConfirmationKey(owner);
    const storage = stubMemoryStorage();
    try {
      storage.set(marker, 'old-denial');
      const service = create(owner);
      const decision = service.observeDataAuthority(requiredValue(service.scope()));
      vi.spyOn(localStorage, 'setItem').mockImplementation((key, value) => {
        storage.set(marker, 'new-denial');
        storage.set(key, value);
      });

      decision(false);

      expect(storage.get(confirmation)).toBe('old-denial');
      expect(storage.get(marker)).toBe('new-denial');
      expect(service.dataRestricted()).toBe(true);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('installs credentials without moving the epoch when the owner stays the same', () => {
    const service = create();
    const install = vi.fn();
    const detach = vi.fn();
    service.onDetach(detach);

    const change = service.transition({ ...A }, 'refresh', install);

    expect(change).toBeNull();
    expect(install).toHaveBeenCalledTimes(1);
    expect(detach).not.toHaveBeenCalled();
    expect(service.epoch()).toBe(0);
    expect(store.dispatch).not.toHaveBeenCalled();
    expect(appReload.restartAtAppRoot).not.toHaveBeenCalled();
  });

  it('detaches and resets the old scope before the new session is installed, then restarts', () => {
    const service = create();
    const order: string[] = [];
    service.onDetach((change) => {
      order.push(`detach:${change.previous?.shopId}->${change.next?.shopId}`);
    });
    store.dispatch.mockImplementation(() => order.push('reset'));
    appReload.restartAtAppRoot.mockImplementation(() => order.push('restart'));

    const change = service.transition(B, 'scope', () => {
      order.push(`install:scope=${service.scope()?.shopId}`);
    });

    expect(order).toEqual(['detach:shop-a->shop-b', 'reset', 'install:scope=shop-b', 'restart']);
    expect(change?.next).toEqual({ ...B, epoch: 1 });
    expect(service.epoch()).toBe(1);
    expect(service.transitioning()).toBe(true);
    expect(store.dispatch).toHaveBeenCalledWith(ShopContextActions.scopeChanged({ epoch: 1, reason: 'scope' }));
  });

  it('restarts only once the old owner\'s drafts are saved', async () => {
    const service = create();
    let finishSave!: () => void;
    service.onDetach(() => new Promise<void>((resolve) => (finishSave = resolve)));

    service.transition(B, 'cross-tab', () => undefined);
    await Promise.resolve();
    expect(appReload.restartAtAppRoot).not.toHaveBeenCalled();

    finishSave();
    await vi.waitFor(() => expect(appReload.restartAtAppRoot).toHaveBeenCalledTimes(1));
  });

  it('restarts after the wait limit when a save never finishes', async () => {
    vi.useFakeTimers();
    try {
      const service = create();
      service.onDetach(() => new Promise<void>(() => undefined));

      service.transition(B, 'cross-tab', () => undefined);
      await vi.advanceTimersByTimeAsync(RESTART_SAVE_WAIT_MS - 1);
      expect(appReload.restartAtAppRoot).not.toHaveBeenCalled();
      await vi.advanceTimersByTimeAsync(1);
      expect(appReload.restartAtAppRoot).toHaveBeenCalledTimes(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it('signs out without restarting and signs in again without hiding content', () => {
    const service = create();

    service.transition(null, 'sign-out', () => undefined);
    expect(service.scope()).toBeNull();
    expect(service.transitioning()).toBe(true);
    expect(appReload.restartAtAppRoot).not.toHaveBeenCalled();

    service.transition({ userId: 'user-2', shopId: 'shop-a' }, 'sign-in', () => undefined);
    expect(service.transitioning()).toBe(false);
    expect(service.epoch()).toBe(2);
    expect(appReload.restartAtAppRoot).not.toHaveBeenCalled();
  });

  it('keeps installing the new scope when a detach hook throws', () => {
    const service = create();
    const install = vi.fn();
    service.onDetach(() => {
      throw new Error('hook failed');
    });
    const later = vi.fn<(change: ScopeChange) => void>();
    service.onDetach(later);

    service.transition(B, 'cross-tab', install);

    expect(install).toHaveBeenCalledTimes(1);
    expect(later).toHaveBeenCalledTimes(1);
    expect(service.isCurrent(B)).toBe(true);
  });

  it('refuses to leave while an owner-bound write is in flight', async () => {
    const service = create();
    const mutation = service.beginMutation();

    await expect(service.prepareToLeave()).resolves.toEqual({ ok: false, reason: 'mutation-in-flight' });

    mutation.release();
    await expect(service.prepareToLeave()).resolves.toEqual({ ok: true });
  });

  it('refuses to leave when a draft cannot be saved under its owner', async () => {
    const service = create();
    service.onLeave(() => Promise.resolve(true));
    const unregister = service.onLeave(() => Promise.reject(new Error('quota')));

    await expect(service.prepareToLeave()).resolves.toEqual({ ok: false, reason: 'draft-save-failed' });

    unregister();
    await expect(service.prepareToLeave()).resolves.toEqual({ ok: true });
  });
});

describe('scopeResetMetaReducer', () => {
  it('drops every feature slice and keeps the scope-independent root slices', () => {
    const inner = vi.fn((state: Record<string, unknown> | undefined) => ({
      appShell: state?.['appShell'],
      httpUi: state?.['httpUi'],
      authRegistration: state?.['authRegistration'],
      customers: state?.['customers'] ?? { ids: [] },
      sales: state?.['sales'] ?? { ids: [] },
    }));
    const reducer = scopeResetMetaReducer(inner);
    const state = {
      appShell: { sidebarCollapsed: true },
      httpUi: { pendingRequests: 2 },
      authRegistration: { step: 1 },
      customers: { ids: ['customer-of-shop-a'] },
      sales: { ids: ['sale-of-shop-a'] },
    };

    const next = reducer(state, ShopContextActions.scopeChanged({ epoch: 3, reason: 'sign-out' }));

    expect(inner).toHaveBeenCalledWith(
      { appShell: state.appShell, httpUi: state.httpUi, authRegistration: state.authRegistration },
      expect.anything(),
    );
    expect(next.customers).toEqual({ ids: [] });
    expect(next.sales).toEqual({ ids: [] });
    expect(next.appShell).toBe(state.appShell);
  });

  it('passes every other action through untouched', () => {
    const inner = vi.fn((state: { value: number } | undefined) => state ?? { value: 0 });
    const reducer = scopeResetMetaReducer(inner);
    const state = { value: 7 };

    expect(reducer(state, { type: '[Other] Action' })).toBe(state);
  });
});
