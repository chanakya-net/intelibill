import { chromium } from '@playwright/test';
import {
  installEmptyFinanceFixture,
  installSecondaryFixtures,
  secondaryFixtureAccount,
  secondaryFixtureOrder,
} from './secondary-surface-fixture';
// Run against baseline and candidate dev servers on ports 4392 and 4391 respectively.
const browser = await chromium.launch();
const fields = ['color', 'backgroundColor', 'borderTopColor', 'fontSize'];
async function sample(origin: string, mode: string, width: number) {
  const context = await browser.newContext({ viewport: { width, height: 900 } });
  const page = await context.newPage();
  await page.addInitScript(mode => { localStorage.setItem('intelibill.theme.v1', mode); }, mode);
  await installSecondaryFixtures(page);
  await page.route('**/api/admin/sessions', route => route.fulfill({ json: { items: [{
    id: 'a4444444-4444-4444-8444-444444444444', isCurrent: true,
    createdAt: '2026-01-01T00:00:00Z', lastSeenAt: '2026-01-01T00:00:00Z', absoluteExpiresAt: '2027-01-01T00:00:00Z',
  }], nextCursor: null } }));
  const take = (selector: string) => page.locator(selector).first().evaluate((element, properties) => {
    const style = getComputedStyle(element);
    return Object.fromEntries(properties.map(property => [property, style[property as keyof CSSStyleDeclaration]]));
  }, fields);
  await page.goto(origin + '/');
  await page.getByRole('heading', { name: 'Granted capabilities' }).waitFor();
  const result: Record<string, unknown> = {};
  for (const selector of ['.adm-shell', '.landing-hero', 'h1', '.capability-card', '.capability-link']) {
    result[selector] = await take(selector);
  }
  if (width < 960) await page.locator('.adm-menu-toggle').click();
  result.footer = await take('.adm-sidebar__footer:visible');
  if (width < 960) await page.keyboard.press('Escape');
  const card = page.locator('.adm-action-card').first();
  await card.hover();
  await card.evaluate(async element => { await Promise.all(element.getAnimations().map(animation => animation.finished)); });
  result.hoveredDescription = await take('.adm-action-card__desc');
  await page.getByTestId('console-language').click();
  await page.locator('.adm-lang-popover').waitFor();
  result.menu = await take('.adm-lang-popover');
  await page.goto(origin + '/security/sessions');
  await page.getByText('Signed in', { exact: true }).waitFor();
  result.label = await take('main dl dt');
  result.button = await take('main button.ib-btn');
  for (const [path, selector] of [
    ['/attention/finance', '.attention-count-card dt'],
    ['/attention/access', '.attention-count-card dt'],
    ['/audit', '.event-time'],
    ['/catalogue', '.plan__meta'],
    ['/auth/mfa-enrollment', '.adm-qr-meta__account'],
    ['/reports/money', '[data-testid=money-currency]'],
  ]) {
    await page.goto(origin + path);
    await page.locator(selector).first().waitFor();
    result[path] = await take(selector);
    if (path === '/attention/access') {
      await page.getByTestId('access-permit-disclaimer').waitFor();
      result.accessPermitDisclaimer = await take('[data-testid=access-permit-disclaimer]');
    }
  }
  result.selectImage = await page.getByTestId('money-currency').evaluate(element => getComputedStyle(element).backgroundImage);
  await page.goto(`${origin}/payments?account=${secondaryFixtureAccount}&order=${secondaryFixtureOrder}`);
  await page.getByTestId('admin-confirmation-list').click();
  await page.locator('.confirmation-row small').first().waitFor();
  result.paymentConfirmationMeta = await take('.confirmation-row small');
  await installEmptyFinanceFixture(page);
  await page.goto(origin + '/attention/finance');
  await page.getByTestId('attention-empty').waitFor();
  result.emptyQueue = await take('[data-testid=attention-empty]');
  await context.close();
  return result;
}
for (const width of [1440, 390]) {
  for (const mode of ['light', 'dark']) {
    const baseline = await sample('http://127.0.0.1:4392', mode, width);
    const candidate = await sample('http://127.0.0.1:4391', mode, width);
    console.log(JSON.stringify({ width, mode, equal: JSON.stringify(baseline) === JSON.stringify(candidate), baseline, candidate }));
    if (JSON.stringify(baseline) !== JSON.stringify(candidate)) process.exitCode = 1;
  }
}
await browser.close();
