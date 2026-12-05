import { expect, type Locator } from '@playwright/test';

/**
 * Asserts that no visible button, alert, or field-error control inside `root`
 * (outside table cells) overflows horizontally or extends past the viewport.
 */
export async function assertNoClippedControls(
  root: Locator,
  selector = 'button,[role="alert"],.field-error',
): Promise<void> {
  const clipped = await root.locator(selector).evaluateAll((nodes) =>
    nodes
      .filter((el) => {
        const rect = el.getBoundingClientRect();
        if (
          !rect.width ||
          !rect.height ||
          getComputedStyle(el).visibility === 'hidden' ||
          el.closest('table')
        ) {
          return false;
        }
        return (
          rect.left < -1 ||
          rect.right > innerWidth + 1 ||
          el.scrollWidth > el.clientWidth + 2
        );
      })
      .map((el) => ({ text: el.textContent?.trim(), class: el.className })),
  );
  expect(clipped, 'clipped action/error boxes').toEqual([]);
}
