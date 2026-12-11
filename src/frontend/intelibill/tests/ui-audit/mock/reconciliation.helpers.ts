import type { Response } from '@playwright/test';
import { expect, type Page, type Route } from '@playwright/test';
import { mockExternalRequests, waitForStablePage } from '../support/audit-page';
import {
  type ListState,
  SHOP_ID,
  DEVICE_ID,
  recoveryResult,
  caseDetail,
  OWNER_ID,
  LOCAL_RECORDS,
  RESOLVED_CASES,
  PAGE_TWO_CASES,
  OPEN_CASES,
} from './reconciliation-data.fixture';

interface ConsoleScenarioOptions {
  readonly listState?: ListState;
  readonly locale?: string;
  readonly seed?: boolean;
  readonly role?: 'Owner' | 'Staff';
  readonly resolveBodies?: Record<string, unknown>[];
  readonly recoveryBodies?: string[];
}

export async function installConsoleScenario(page: Page, options: ConsoleScenarioOptions): Promise<void> {
  const listState = options.listState ?? 'ready';
  await mockExternalRequests(page, {
    authenticated: true,
    locale: options.locale ?? 'en-IN',
    localStorageEntries: { [`intelibill.offlineSales.deviceId.v1:${SHOP_ID}`]: DEVICE_ID },
  });
  if (options.role === 'Staff') await mockStaffRole(page);

  let resolveAttempts = 0;
  await page.route('**/api/offline-reconciliation**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());

    if (request.method() === 'GET' && url.pathname === '/api/offline-reconciliation') {
      await fulfillList(route, url, listState);
      return;
    }

    if (request.method() === 'POST' && url.pathname === '/api/offline-reconciliation/recovery-submissions') {
      return respondToRecovery(route, options);
    }

    const resolveMatch = url.pathname.match(/^\/api\/offline-reconciliation\/([^/]+)\/resolve$/);
    if (request.method() === 'POST' && resolveMatch) {
      options.resolveBodies?.push(request.postDataJSON() as Record<string, unknown>);
      resolveAttempts += 1;
      if (resolveAttempts === 1) {
        await fulfillJson(route, { title: 'Reconciliation.CaseVersionConflict', status: 409 }, 409);
        return;
      }
      await fulfillJson(
        route,
        caseDetail(resolveMatch[1], {
          version: 9,
          status: 'Resolved',
          resolution: 'LinkExistingSale',
          resolutionReason: 'Matched the paper copy to the posted sale.',
          resolvedAt: '2026-11-03T10:00:00.000Z',
          resolvedBy: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
          availableActions: [],
        }),
      );
      return;
    }

    const detailMatch = url.pathname.match(/^\/api\/offline-reconciliation\/([^/]+)$/);
    if (request.method() === 'GET' && detailMatch) {
      if (listState === 'loading') await delay(800);
      // The reload after a conflict answers the newer version the reviewer must look at again.
      await fulfillJson(route, caseDetail(detailMatch[1], resolveAttempts > 0 ? { version: 8 } : {}));
      return;
    }

    await route.fulfill({ status: 404, contentType: 'application/json', body: '{}' });
  });

  await page.route('**/api/sales/offline-sync', async (route) => {
    const body = route.request().postDataJSON() as { sales: { clientSaleId: string; invoiceNumber: string }[] };
    await fulfillJson(route, {
      results: body.sales.map((sale) => ({
        clientSaleId: sale.clientSaleId,
        status: 'Synced',
        saleId: `sale-${sale.clientSaleId}`,
        invoiceNumber: sale.invoiceNumber,
        errors: [],
        warnings: [],
      })),
    });
  });

  if (options.seed) await seedQueue(page, LOCAL_RECORDS);
}

async function seedQueue(page: Page, records: typeof LOCAL_RECORDS): Promise<void> {
  await page.goto('/');
  await page.evaluate(async (seed) => {
    const database = await new Promise<IDBDatabase>((resolve, reject) => {
      const request = indexedDB.open('intelibill-offline-sales-queue', 1);
      request.onupgradeneeded = () => {
        if (!request.result.objectStoreNames.contains('queued-sales')) {
          request.result.createObjectStore('queued-sales', { keyPath: 'key' });
        }
      };
      request.onsuccess = () => resolve(request.result);
      request.onerror = () => reject(request.error);
    });
    await new Promise<void>((resolve, reject) => {
      const tx = database.transaction('queued-sales', 'readwrite');
      seed.forEach((record) => tx.objectStore('queued-sales').put(record));
      tx.oncomplete = () => resolve();
      tx.onerror = () => reject(tx.error);
    });
    database.close();
  }, records);
}

export async function visitConsole(page: Page): Promise<void> {
  await page.goto('/sales/offline-reconciliation');
  await waitForStablePage(page);
  await expect(page.locator('.reconciliation-page')).toBeVisible();
}

export function waitForList(page: Page, status: string, pageNumber: string): Promise<Response> {
  return page.waitForResponse((response) => {
    const url = new URL(response.url());
    return (
      url.pathname === '/api/offline-reconciliation' &&
      url.searchParams.get('status') === status &&
      url.searchParams.get('page') === pageNumber
    );
  });
}

async function fulfillList(route: Route, url: URL, state: ListState): Promise<void> {
  if (state === 'loading') await delay(1_000);
  if (state === 'error') {
    await fulfillJson(route, { title: 'UiAudit.Unavailable', status: 503 }, 503);
    return;
  }

  const status = url.searchParams.get('status') ?? 'open';
  const pageNumber = Number(url.searchParams.get('page') ?? '1');
  const items =
    state === 'empty' ? [] : status === 'resolved' ? RESOLVED_CASES : pageNumber === 2 ? PAGE_TWO_CASES : OPEN_CASES;
  await fulfillJson(route, {
    items,
    page: pageNumber,
    pageSize: 20,
    totalCount: state === 'empty' ? 0 : status === 'resolved' ? 1 : 23,
    unresolvedCount: state === 'empty' ? 0 : 3,
  });
}

export async function closeMobileDetailIfOpen(page: Page): Promise<void> {
  const dialog = page.getByRole('dialog');
  if (await dialog.isVisible()) {
    await page.locator('.case-detail .close-detail-btn').click();
    await expect(dialog).toBeHidden();
  }
}

export async function assertNoPageOverflow(page: Page): Promise<void> {
  const dimensions = await page.evaluate(() => ({
    body: document.body.scrollWidth,
    document: document.documentElement.scrollWidth,
    viewport: window.innerWidth,
  }));
  expect(dimensions.body).toBeLessThanOrEqual(dimensions.viewport + 5);
  expect(dimensions.document).toBeLessThanOrEqual(dimensions.viewport + 5);
}

export async function fulfillJson(route: Route, body: unknown, status = 200): Promise<void> {
  await route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
}

async function delay(milliseconds: number): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve, milliseconds));
}

async function respondToRecovery(route: Route, options: ConsoleScenarioOptions) {
  const body = route.request().postData() ?? '';
  options.recoveryBodies?.push(body);
  if ((options.recoveryBodies?.length ?? 0) === 1) {
    await fulfillJson(route, { title: 'Recovery.BundleChecksumMismatch', status: 400 }, 400);
    return;
  }
  await fulfillJson(route, recoveryResult());
}

async function mockStaffRole(page: Page) {
  await page.addInitScript(() => {
    const key = 'inventory.auth.session.local';
    const session = JSON.parse(localStorage.getItem(key) ?? '{}') as { shops?: { role: string }[] };
    if (session.shops) session.shops = session.shops.map((shop) => ({ ...shop, role: 'Staff' }));
    localStorage.setItem(key, JSON.stringify(session));
  });
  await page.route('**/api/shops/me', async (route) =>
    fulfillJson(route, [{ shopId: SHOP_ID, shopName: 'UI Audit Shop', role: 'Staff', isDefault: true, lastUsedAt: null }]),
  );
}
