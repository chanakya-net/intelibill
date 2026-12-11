import { requiredValue } from '../../helpers/required-value';
import { expect, type Page, type Route } from '@playwright/test';
import type {
  InventoryAdjustmentHistoryItem,
  InventoryBatchDto,
} from '../../../src/app/features/inventory/services/inventory.models';
import {
  expectAxeColorContrastClean,
  expectCloseRgb,
  expectContrastAtLeast,
  hexToCssRgb,
  hexToRgb,
  parseRgbaChannels,
  readRootTokenRgb,
  sampleElementColors,
  type ApprovedPaletteSpec,
} from '../fixtures/palette-audit.helper';

type RequestState = 'ready' | 'empty' | 'loading' | 'error' | 'pending';
interface PendingMutation { readonly route: Route; readonly body: Record<string, unknown> }
export type AdjustmentBatch = Omit<
  InventoryBatchDto,
  'version' | 'receiptValueId' | 'receiptStatus' | 'receiptOriginalTotalCost'
  | 'receiptTotalCost' | 'receiptVersion' | 'uom' | 'quantityScale'
>;

export interface Scenario {
  history: RequestState; batches: RequestState; adjust: RequestState; void: RequestState;
  rows: InventoryAdjustmentHistoryItem[]; inventory: AdjustmentBatch[];
  pendingAdjust?: PendingMutation; pendingVoid?: PendingMutation;
  observedErrors: { readonly url: string; readonly status: number }[];
}

export async function assertAdjustmentControlsAndPressedPrimary(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<void> {
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(page.locator('html')).toHaveAttribute('data-palette', spec.id);

  const checkbox = page.locator('#adjustment-include-voided');
  await checkbox.check();
  await expect(checkbox).toBeChecked();
  expectCloseRgb(
    (await sampleElementColors(checkbox)).accentColor,
    hexToRgb(spec[mode].primary),
    `${spec.id} ${mode} include-voided checkbox accent`,
  );

  const mutedToken = parseRgbaChannels(await readRootTokenRgb(page, '--ib-muted-on-surface-2'));
  const mutedTarget = isMobile
    ? page.locator('.adjustment-card-info span').first()
    : page.locator('.item-cell span').first();
  await expect(mutedTarget).toBeVisible();
  expectCloseRgb(
    (await sampleElementColors(mutedTarget)).color,
    [mutedToken[0], mutedToken[1], mutedToken[2]],
    `${spec.id} ${mode} adjustment muted text`,
  );
  const negativeMoney = isMobile
    ? page.locator('.adjustment-card .money--negative').first()
    : page.locator('.desktop-table .money--negative').first();
  await expect(negativeMoney).toBeVisible();
  await expectContrastAtLeast(negativeMoney, 4.5, `${spec.id} ${mode} negative cost impact`);
  await expectAxeColorContrastClean(page, '.adjustments-page');
  if (isMobile) {
    await expect(page.locator('.adjustment-card').first()).toHaveCSS(
      'background-color',
      hexToCssRgb(spec[mode].surface),
    );
  }

  const newButton = page.getByTestId('new-adjustment-action');
  await newButton.scrollIntoViewIfNeeded();
  const box = await newButton.boundingBox();
  expect(box).not.toBeNull();
  const activeBgToken = parseRgbaChannels(await readRootTokenRgb(page, '--ib-primary-active'));
  await page.mouse.move(requiredValue(box).x + requiredValue(box).width / 2, requiredValue(box).y + requiredValue(box).height / 2);
  await page.mouse.down();
  const pressedSample = await sampleElementColors(newButton);
  await page.mouse.up();
  expectCloseRgb(
    pressedSample.background,
    [activeBgToken[0], activeBgToken[1], activeBgToken[2]],
    `${spec.id} ${mode} primary active pressed fill`,
  );
}

export async function assertAdjustmentLookupMenuPalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const dialog = page.locator('.cdk-overlay-pane.adjustment-row-form-dialog [role="dialog"]');
  await expect(dialog).toBeVisible();
  const mutedToken = parseRgbaChannels(await readRootTokenRgb(page, '--ib-muted'));
  const mutedSurface2 = parseRgbaChannels(await readRootTokenRgb(page, '--ib-muted-on-surface-2'));
  expectCloseRgb(
    (await sampleElementColors(dialog.locator('.batch-autocomplete__icon'))).color,
    [mutedToken[0], mutedToken[1], mutedToken[2]],
    `${spec.id} ${mode} lookup icon muted color`,
  );
  await dialog.locator('#adjustment-batch').click();
  const menu = dialog.locator('.batch-autocomplete__menu:visible');
  await expect(menu).toBeVisible();
  await expect(menu).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
  expectCloseRgb(
    (await sampleElementColors(menu.locator('.batch-option span').first())).color,
    [mutedSurface2[0], mutedSurface2[1], mutedSurface2[2]],
    `${spec.id} ${mode} lookup option subtitle`,
  );
  await expectContrastAtLeast(menu.locator('.batch-option strong').first(), 4.5, 'lookup option title');
  await menu.getByText('BATCH-EMPTY-LONG', { exact: false }).click();
  const validation = dialog.getByTestId('adjustment-validation');
  await expect(validation).toBeVisible();
  await expectContrastAtLeast(validation, 4.5, `${spec.id} ${mode} adjustment validation message`);
  await expectAxeColorContrastClean(page, '.cdk-overlay-pane.adjustment-row-form-dialog .ib-modal');
  await dialog.getByTestId('cancel-adjustment-action').click();
  await expect(dialog).toBeHidden();
}

export async function assertVoidDangerContrastAndToasts(
  page: Page,
  scenario: Scenario,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  await openVoidDialog(page);
  const voidDialog = page.getByTestId('void-adjustment-dialog');
  const confirmVoid = page.getByTestId('confirm-void-action');
  await expect(confirmVoid).toBeDisabled();
  await expect(confirmVoid).toHaveCSS('opacity', '0.55');
  await expectContrastAtLeast(
    voidDialog.locator('.void-summary span'),
    4.5,
    `${spec.id} ${mode} void summary subtitle`,
  );

  await voidDialog.locator('textarea').fill('   ');
  await voidDialog.locator('textarea').blur();
  const voidValidation = voidDialog.getByTestId('void-validation');
  await expect(voidValidation).toBeVisible();
  await expectContrastAtLeast(voidValidation, 4.5, `${spec.id} ${mode} void validation message`);

  await voidDialog.locator('textarea').fill('Verified palette void reason');
  await expect(confirmVoid).toBeEnabled();
  await expectContrastAtLeast(confirmVoid, 4.5, `${spec.id} ${mode} enabled solid danger button`);
  await confirmVoid.hover();
  await expectContrastAtLeast(confirmVoid, 4.5, `${spec.id} ${mode} hovered solid danger button`);
  await expectAxeColorContrastClean(page, '.cdk-overlay-pane.void-adjustment-dialog .ib-modal');

  await confirmVoid.click();
  await expect(voidDialog).toBeHidden();
  await assertAdjustmentStatusAndAlertToasts(page, scenario, spec, mode);
}

async function assertAdjustmentStatusAndAlertToasts(
  page: Page,
  scenario: Scenario,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
): Promise<void> {
  const successToast = toast(page, 'Adjustment voided successfully');
  await expect(successToast).toBeVisible();
  await expect(successToast).toHaveAttribute('role', 'status');
  await expect(successToast.locator('svg').first()).toBeVisible();
  await expectContrastAtLeast(successToast.locator('strong'), 4.5, `${spec.id} ${mode} status toast`);

  scenario.void = 'error';
  await openVoidDialog(page);
  const voidDialog = page.getByTestId('void-adjustment-dialog');
  await voidDialog.locator('textarea').fill('Trigger danger alert toast');
  await page.getByTestId('confirm-void-action').click();
  const alertToast = toast(page, 'Void rejected by deterministic fixture.');
  await expect(alertToast).toBeVisible();
  await expect(alertToast).toHaveAttribute('role', 'alert');
  await expect(alertToast.locator('svg').first()).toBeVisible();
  await expectContrastAtLeast(alertToast.locator('strong'), 4.5, `${spec.id} ${mode} alert toast`);
}

export async function openVoidDialog(page: Page): Promise<void> {
  await page.getByTestId('void-adjustment-action').filter({ visible: true }).first().click();
  await expect(page.getByTestId('void-adjustment-dialog')).toBeVisible();
}

export function visibleRows(page: Page) {
  return page.locator('.desktop-table tbody tr:visible, .adjustment-card-item:visible');
}

export function toast(page: Page, text: string) {
  return page.locator('.ib-toast:visible').filter({ hasText: text });
}
