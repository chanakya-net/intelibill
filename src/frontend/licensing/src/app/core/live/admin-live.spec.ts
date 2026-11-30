import { afterEach, describe, expect, it, vi } from 'vitest';
import { probeAdminLiveAccess } from './admin-live';

describe('provider live reconnect authority', () => {
  afterEach(() => vi.unstubAllGlobals());
  it.each([
    ['/api/admin/live/registered-shops', ['billing']],
    ['/api/admin/live/finance', ['shop-registrations.read']],
  ] as const)('refuses the same session after its required grant is removed on %s', async (path, capabilities) => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json({ sessionId: 'current', capabilities })));
    await expect(probeAdminLiveAccess(path, 'current', new AbortController().signal)).resolves.toBe('grant');
  });
});
