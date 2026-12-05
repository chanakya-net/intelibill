import { expect, type Page } from '@playwright/test';

export async function chooseStatusFilter(
  page: Page,
  id: string,
  name: string | RegExp,
): Promise<void> {
  const button = page
    .locator(`#${id}.ib-seg-filter`)
    .getByRole('button', { name, exact: true });
  await button.click();
  await expect(button).toHaveAttribute('aria-pressed', 'true');
}
