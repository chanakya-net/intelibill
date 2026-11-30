import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../../../core/auth/auth.service';
import { HubConnectionFactory } from '../../../core/services/hub-connection.factory';
import { BillingRealtime, type BillingInvalidation } from './billing-realtime.service';

interface Observer {
  next(value: { catalogue: string; account: string | null }): void;
}

describe('BillingRealtime', () => {
  const account = '12345678-1234-4234-8234-123456789012';
  const session = signal({ user: { id: 'payer' }, sessionId: 'one', accessToken: 'first' });
  const observers: Observer[] = [];
  const reconnect = vi.fn();
  const stream = vi.fn(() => ({
    subscribe: (observer: Observer) => {
      observers.push(observer);
      return { dispose: vi.fn() };
    },
  }));
  const connection = {
    start: vi.fn().mockResolvedValue(undefined),
    stop: vi.fn().mockResolvedValue(undefined),
    onclose: vi.fn(),
    onreconnected: (handler: () => void) => reconnect.mockImplementation(handler),
    stream,
  };
  const createStreaming = vi.fn(() => connection);
  const seen = () => vi.fn<(change: BillingInvalidation) => void>();

  beforeEach(() => {
    vi.clearAllMocks();
    observers.length = 0;
    session.set({ user: { id: 'payer' }, sessionId: 'one', accessToken: 'first' });
    TestBed.configureTestingModule({
      providers: [
        BillingRealtime,
        { provide: AuthService, useValue: { session } },
        { provide: HubConnectionFactory, useValue: { createStreaming } },
      ],
    });
  });

  async function flush() {
    TestBed.tick();
    await Promise.resolve();
  }

  it('shares one scoped watcher, compares opaque stamps, and catches up again after reconnect', async () => {
    const realtime = TestBed.inject(BillingRealtime);
    const first = seen();
    const second = seen();
    const a = realtime.watch(account).subscribe(first);
    const b = realtime.watch(account).subscribe(second);
    await flush();

    expect(createStreaming).toHaveBeenCalledTimes(1);
    expect(stream).toHaveBeenCalledExactlyOnceWith('WatchBilling', account);
    observers[0].next({ catalogue: 'c1', account: 'a1' });
    observers[0].next({ catalogue: 'c1', account: 'a1' });
    observers[0].next({ catalogue: 'c2', account: 'a1' });
    observers[0].next({ catalogue: 'c2', account: 'a2' });
    expect(first.mock.calls.flat()).toEqual([
      { catalogue: true, account: true },
      { catalogue: true, account: false },
      { catalogue: false, account: true },
    ]);
    expect(second.mock.calls).toEqual(first.mock.calls);

    reconnect();
    observers[0].next({ catalogue: 'retired', account: 'retired' });
    observers[1].next({ catalogue: 'c2', account: 'a2' });
    expect(first).toHaveBeenCalledTimes(4);
    expect(first).toHaveBeenLastCalledWith({ catalogue: true, account: true });

    a.unsubscribe();
    b.unsubscribe();
    expect(connection.stop).toHaveBeenCalledTimes(1);
  });

  it('supports catalogue with no shop and retires callbacks as soon as an actor changes', async () => {
    const listener = seen();
    const sub = TestBed.inject(BillingRealtime).watch(null).subscribe(listener);
    await flush();
    expect(stream).toHaveBeenCalledExactlyOnceWith('WatchBilling', null);
    observers[0].next({ catalogue: 'c1', account: null });
    session.set({ user: { id: 'new-payer' }, sessionId: 'two', accessToken: 'second' });
    observers[0].next({ catalogue: 'stale', account: null });
    expect(listener).toHaveBeenCalledExactlyOnceWith({ catalogue: true, account: false });
    await flush();
    expect(connection.stop).toHaveBeenCalledTimes(1);
    expect(createStreaming).toHaveBeenCalledTimes(2);
    sub.unsubscribe();
  });
});
