import { requiredValue } from './required-value';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { expect, test, type Browser, type Page, type Response } from '@playwright/test';
import { fillSecret, otp } from './admin-recovery-fixture';

interface Fixture {
  staleAccount: string;
  observedShop: string;
  unavailableShop: string;
  observedRestriction: string;
  unavailableRestriction: string;
  permitEnd: string;
  bridgeAccount: string;
  bridgeException: string;
  grantAccount: string;
  grantId: string;
  grantTermId: string;
  recoveryId: string;
  targetEmail: string;
  step: number;
  password: string;
  operators: Record<string, { Email: string; Seed: string }>;
}

const scratch = requiredValue(process.env['ACCESS_ATTENTION_TEMPORARY']);
const origin = requiredValue(process.env['ACCESS_ATTENTION_ADMIN_WEB']);
const evidence = requiredValue(process.env['ACCESS_ATTENTION_EVIDENCE_DIR']);
const fixture: Fixture = JSON.parse(readFileSync(join(scratch, 'fixture.json'), 'utf8'));

async function signIn(page: Page, role: string) {
  const operator = fixture.operators[role];
  await page.goto(origin + '/auth/sign-in');
  await page.getByLabel('Email', { exact: true }).fill(operator.Email);
  await fillSecret(page, 'Password', fixture.password);
  await fillSecret(page, 'Authenticator code', otp(operator.Seed, fixture.step));
  const signed = page.waitForResponse((r) => r.url().endsWith('/api/admin/auth/sign-in') && r.request().method() === 'POST');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  expect((await signed).status()).toBe(200);
  await expect(page).toHaveURL(origin + '/');
}

function attentionResponse(page: Page) {
  return page.waitForResponse((r) => r.url().includes('/api/admin/attention/access') && r.request().method() === 'GET');
}

async function checkedJson(response: Response) {
  expect(response.status()).toBe(200);
  expect(response.headers()['cache-control']).toContain('no-store');
  const data = await response.json();
  const serialized = JSON.stringify(data);
  expect(serialized).not.toContain('pricePaise');
  expect(serialized).not.toContain(fixture.targetEmail);
  return data;
}

async function checkSecurityOperator(page: Page) {
  await page.setViewportSize({ width: 1440, height: 900 });
  await signIn(page, 'security-administrator');
  const firstRead = attentionResponse(page);
  await page.getByRole('link', { name: 'Access Attention' }).click();
  const payload = await checkedJson(await firstRead);
  await expect(page).toHaveURL(origin + '/attention/access');
  expect(payload.allowedKinds).toEqual(['StaleAcknowledgement', 'DeliveryDeadLetter']);

  const observedRow = page.locator(`[data-testid="access-attention-row"][data-item-id="${fixture.observedRestriction}"]`);
  const unavailableRow = page.locator(`[data-testid="access-attention-row"][data-item-id="${fixture.unavailableRestriction}"]`);
  await expect(observedRow).toBeVisible();
  await expect(unavailableRow).toBeVisible();
  await expect(observedRow.getByTestId('access-saved-state')).toContainText('waiting for merchant confirmation');
  await expect(observedRow.getByTestId('access-applied-state')).toContainText('Account rev');
  await expect(observedRow.getByTestId('access-permit-state')).toHaveText('Observed');
  await expect(observedRow.getByTestId('access-permit-disclaimer')).toContainText('do not revoke an already-issued offline permit');
  await expect(unavailableRow.getByTestId('access-permit-unavailable')).toContainText('unavailable');
  await expect(page.locator('main')).not.toContainText('₹');

  await page.screenshot({ path: join(evidence, 'desktop.png'), fullPage: true });

  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByTestId('access-attention-locale').selectOption('hi-IN');
  await expect(page.locator('h1')).toHaveText('एक्सेस और डिलीवरी ध्यान');
  await expect(observedRow.getByTestId('access-permit-state')).toHaveText('देखा गया');
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  await page.screenshot({ path: join(evidence, 'narrow.png'), fullPage: true });

  await page.getByTestId('access-attention-locale').selectOption('en-IN');
  await page.setViewportSize({ width: 1440, height: 900 });

  const action = observedRow.getByTestId('access-attention-action');
  await action.focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(
    origin + '/restrictions?account=' + fixture.staleAccount + '&shop=' + fixture.observedShop,
  );
  await expect(page.locator('#restriction-account')).toHaveAttribute('value', fixture.staleAccount);

  writeFileSync(join(scratch, 'ack.req'), 'deliver');
  await expect.poll(() => existsSync(join(scratch, 'ack.ack')), { timeout: 60_000 }).toBe(true);

  const afterAckRead = attentionResponse(page);
  await page.goto(origin + '/attention/access');
  await checkedJson(await afterAckRead);
  await expect(page.locator(`[data-testid="access-attention-row"][data-item-id="${fixture.observedRestriction}"]`)).toHaveCount(0);
  await expect(page.locator(`[data-testid="access-attention-row"][data-item-id="${fixture.unavailableRestriction}"]`)).toHaveCount(0);

  const timelineRead = page.waitForResponse((r) =>
    r.url().includes(`/api/admin/accounts/${fixture.staleAccount}/access-overview`),
  );
  await page.goto(origin + `/accounts/${fixture.staleAccount}/timeline?shop=${fixture.observedShop}`);
  const overview = await checkedJson(await timelineRead);
  const shop = overview.items.find((entry: { shopId: string }) => entry.shopId === fixture.observedShop);
  expect(shop.propagation.state).toBe('Applied');
  expect(shop.devices.outstandingPermits).toBe(1);
  await expect(page.getByTestId('propagation-state')).toContainText('Applied');
  await expect(page.getByTestId('devices-outstanding')).toHaveText('1');
}

async function checkLicensingManager(browser: Browser) {
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  const scopedReads: { status: number; code?: string; itemCount?: number }[] = [];
  page.on('response', async (response) => {
    const url = new URL(response.url());
    if (url.pathname !== '/api/admin/attention/access' || url.searchParams.get('itemId') !== fixture.grantId) return;
    const body: { code?: string; items?: unknown[] } = await response.json().catch(() => ({}));
    scopedReads.push({ status: response.status(), code: body.code, itemCount: body.items?.length });
    writeFileSync(join(evidence, 'scoped-grant-diagnostic.json'), JSON.stringify(scopedReads));
  });
  try {
    await signIn(page, 'licensing-manager');
    const firstRead = attentionResponse(page);
    await page.goto(origin + '/attention/access');
    const payload = await checkedJson(await firstRead);
    expect(payload.allowedKinds).toContain('EndingException');
    expect(payload.allowedKinds).not.toContain('ReviewedRecovery');

    const bridgeRow = page.locator('[data-testid="access-attention-row"][data-subkind="CourtesyBridge"]');
    await expect(bridgeRow).toBeVisible();
    await bridgeRow.getByTestId('access-attention-action').focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(
      origin + `/accounts/${fixture.bridgeAccount}/coverage-exceptions?exception=${fixture.bridgeException}`,
    );
    await expect(page.getByTestId('exception-preview')).toBeVisible();

    const backRead = attentionResponse(page);
    await page.goto(origin + '/attention/access');
    await checkedJson(await backRead);

    const grantRow = page.locator(`[data-testid="access-attention-row"][data-item-id="${fixture.grantId}"]`);
    await expect(grantRow).toBeVisible();
    await grantRow.getByTestId('access-attention-action').focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(
      origin
        + `/accounts?account=${fixture.grantAccount}&focus=grant&term=${fixture.grantTermId}&item=${fixture.grantId}`
        + '&kind=EndingException',
    );
    await expect(page.getByTestId('linked-attention-banner')).toBeVisible();
    await expect(page.getByTestId('focused-grant-panel')).toBeVisible();
  } finally {
    await page.close();
  }
}

async function checkPlatformOwner(browser: Browser) {
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  try {
    await signIn(page, 'platform-owner');
    const firstRead = attentionResponse(page);
    await page.goto(origin + '/attention/access');
    const payload = await checkedJson(await firstRead);
    expect(payload.allowedKinds).toEqual(['ReviewedRecovery']);

    const recoveryRow = page.locator(`[data-testid="access-attention-row"][data-item-id="${fixture.recoveryId}"]`);
    await expect(recoveryRow).toBeVisible();
    await recoveryRow.getByTestId('access-attention-action').focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(origin + `/security/recovery?recovery=${fixture.recoveryId}`);
    await expect(page.getByTestId('linked-recovery-card')).toBeVisible();
    await expect(page.getByTestId('linked-recovery-id')).toHaveText(fixture.recoveryId);
    await expect(page.getByTestId('linked-recovery-reason')).toHaveText('AuthenticatorLost');
    await expect(page.locator('main')).not.toContainText(fixture.targetEmail);
    await expect(page.getByTestId('reset-code')).toHaveCount(0);
  } finally {
    await page.close();
  }
}

test('OperatorOpensAuthorizedAccessAttention', async ({ page, browser }) => {
  await checkSecurityOperator(page);
  await checkLicensingManager(browser);
  await checkPlatformOwner(browser);
});
