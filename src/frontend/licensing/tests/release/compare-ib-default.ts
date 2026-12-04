import { chromium } from '@playwright/test';
// Run against baseline and candidate dev servers on ports 4392 and 4391 respectively.
const browser = await chromium.launch();
const fields = ['color', 'backgroundColor', 'borderTopColor', 'fontSize'];
async function sample(origin: string, mode: string, width: number) {
  const context = await browser.newContext({ viewport: { width, height: 900 } });
  const page = await context.newPage();
  await page.addInitScript(mode => { localStorage.setItem('intelibill.theme.v1', mode); }, mode);
  await page.route('**/api/admin/auth/session', route => route.fulfill({ json: {
    adminId: 'a3333333-3333-4333-8333-333333333333', sessionId: 'a4444444-4444-4444-8444-444444444444',
    capabilities: ['billing', 'support'], accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
  } }));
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
  await page.getByTestId('console-language').click();
  await page.locator('.adm-lang-popover').waitFor();
  result.menu = await take('.adm-lang-popover');
  await page.goto(origin + '/security/sessions');
  await page.getByText('Signed in', { exact: true }).waitFor();
  result.label = await take('main dl dt');
  result.button = await take('main button.ib-btn');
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
