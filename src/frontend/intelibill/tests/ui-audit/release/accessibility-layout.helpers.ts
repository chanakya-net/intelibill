import AxeBuilder from '@axe-core/playwright';
import { expect, type Page, type Locator } from '@playwright/test';

export async function settle(page: Page) {
  await page.evaluate(async () => {
    await document.fonts.ready;
    await Promise.all(
      document
        .getAnimations()
        .filter((a) => a.effect?.getTiming().iterations !== Infinity)
        .map((a) => a.finished.catch(() => {})),
    );
  });
}
export async function scan(page: Page, selector: string) {
  // Full-page scans use a fixed viewport origin so sticky shell controls do not
  // partially obscure a target left above the viewport by the preceding journey.
  if (selector !== '.ib-modal' && selector !== '.account-statement-dialog') {
    await page.evaluate(() => window.scrollTo(0, 0));
  }
  await settle(page);
  const result = await new AxeBuilder({ page })
    .include(selector)
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(
    result.violations.map((v) => ({
      id: v.id,
      impact: v.impact,
      nodes: v.nodes.map((n) => ({ target: n.target, html: n.html, summary: n.failureSummary })),
    })),
    `axe ${selector}`,
  ).toEqual([]);
}
export async function layout(page: Page, root: Locator) {
  expect(
    await page.evaluate(() => document.documentElement.scrollWidth - innerWidth),
    JSON.stringify(
      await page.locator('body *').evaluateAll((nodes) =>
        nodes
          .filter(
            (e) =>
              e.getBoundingClientRect().right > innerWidth + 1 && e.getBoundingClientRect().width,
          )
          .map((e) => ({
            tag: e.tagName,
            cls: e.className,
            text: e.textContent?.slice(0, 100),
            w: e.getBoundingClientRect().width,
            right: e.getBoundingClientRect().right,
          }))
          .slice(0, 20),
      ),
    ),
  ).toBeLessThanOrEqual(1);
  for (const region of await root
    .locator(
      '.statement-table-wrap, .cases-table-wrap, .ib-table-wrap, .p-datatable-table-container, .invoice__items-scroll',
    )
    .all()) {
    if (await region.evaluate((el) => el.scrollWidth > el.clientWidth + 1)) {
      await expect(region).toHaveAttribute('role', 'region');
      await expect(region).toHaveAccessibleName(/.+/);
      await region.focus();
      await page.keyboard.press('ArrowRight');
      await expect.poll(() => region.evaluate((el) => el.scrollLeft)).toBeGreaterThan(0);
    }
  }
  const clipped = await root.locator('button,[role="alert"],.field-error').evaluateAll((nodes) =>
    nodes
      .filter((el) => {
        const r = el.getBoundingClientRect();
        if (
          !r.width ||
          !r.height ||
          getComputedStyle(el).visibility === 'hidden' ||
          el.closest('table')
        )
          return false;
        return r.left < -1 || r.right > innerWidth + 1 || el.scrollWidth > el.clientWidth + 2;
      })
      .map((el) => ({ text: el.textContent?.trim(), class: el.className })),
  );
  expect(clipped, 'clipped action/error boxes').toEqual([]);
}
