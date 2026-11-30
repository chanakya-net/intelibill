import type { Locator, Page } from '@playwright/test';

const initialized = new WeakSet<Page>();

export async function serveChoices(page: Page, accounts: string[], shops: string[] = [], csrf = true) {
  if (initialized.has(page)) return;
  initialized.add(page);
  await page.routeWebSocket('**/api/admin/live/finance', socket => {
    socket.onMessage(frame => {
      if (String(frame).includes('"protocol"')) socket.send('{}\x1e');
    });
  });
  if (csrf) {
    await page.route('**/api/admin/auth/sign-in/context', route => route.fulfill({ json: { requestToken: 'fixture-csrf' } }));
  }
  await page.route('**/api/admin/**/lookups/**', async route => {
    const parent = new URL(route.request().url()).pathname.split('/')[4];
    return route.fulfill({ json: { accountId: parent, items: shops.map((id, i) => ({
      id, name: 'Fixture shop ' + (i + 1), reference: 'SHP-TEST-000' + i,
    })), nextCursor: null } });
  });
  await page.route('**/api/admin/lookups/billing-accounts', route => route.fulfill({ json: {
    items: accounts.map((id, i) => ({ id, name: 'Fixture account ' + (i + 1), reference: 'ACC-TEST-000' + i })), nextCursor: null,
  } }));
  await page.route('**/api/admin/lookups/descriptors', route => route.fulfill({ json: {
    items: route.request().postDataJSON().targets.map((target: { accountId: string; orderId?: string }) => ({
      ...target, accountName: 'Fixture account', accountReference: 'ACC-TEST-0001',
      orderName: 'Monthly plan', orderReference: target.orderId ? 'ORD-TEST-0001' : null,
    })),
  } }));
}

export async function selectFixture(trigger: Locator, id: string) {
  await trigger.click();
  const panelId = await trigger.getAttribute('aria-controls');
  const scope = panelId ? trigger.page().locator('#' + panelId) : trigger.page();
  await scope.locator('[data-record-id="' + id + '"]').click();
}
