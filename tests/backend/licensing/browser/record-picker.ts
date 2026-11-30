import { expect, type Locator } from '@playwright/test';

/** Choose an actual server-returned option. The empty-query path exercises the same browse flow as an operator. */
export async function chooseRecord(trigger: Locator, recordId: string, browseOnly = false): Promise<void> {
  await trigger.click();
  const picker = trigger.locator('xpath=ancestor::ib-record-picker');
  if (!browseOnly) await picker.getByRole('searchbox').fill(recordId);
  const option = picker.locator('[data-record-id="' + recordId + '"]');
  if (browseOnly) {
    while (true) {
      await expect(picker.locator('[aria-busy]')).toHaveAttribute('aria-busy', 'false');
      if (await option.count()) break;
      const more = picker.getByRole('button', { name: /more/i });
      if (!await more.count()) break;
      await more.click();
    }
  }
  await expect(option).toBeVisible();
  await option.click();
}
