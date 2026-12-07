import { expect, test, type Page } from '@playwright/test';
import { join } from 'node:path';

import { mockExternalRequests } from '../support/audit-page';

const SAMPLE_SUMMARY = {
  returnType: 'Gstr1',
  periodKind: 'Month',
  period: '2026-12',
  periodStart: '2026-12-01',
  periodEnd: '2026-12-31',
  fp: '122026',
  gstin: '29ABCDE1234F1Z5',
  filingFrequency: 'Monthly',
  status: 'Open',
  preparedAt: null,
  preparedHash: null,
  filedAt: null,
  filedOn: null,
  arn: null,
  figuresHash: 'd'.repeat(64),
  isDraft: true,
  carriedForwardCount: 0,
  unprojectedSalesCount: 0,
  totals: {
    taxableValue: 101550,
    igst: 18036,
    cgst: 121.5,
    sgstUtgst: 121.5,
    cess: 0,
    documentCount: 15,
  },
  sectionCounts: {
    b2b: 2,
    b2cl: 1,
    b2cs: 2,
    cdnr: 1,
    cdnur: 0,
    exemp: 1,
    hsnB2b: 1,
    hsnB2c: 5,
    docs: 2,
  },
  sections: {
    b2b: [
      {
        recipientGstin: '27QAACT7289Q1ZX',
        recipientName: 'West Buyer',
        invoiceNumber: 'GQ/2627/000004',
        invoiceDate: '2026-12-07',
        invoiceValue: 236,
        placeOfSupply: '27',
        rate: 18,
        taxableValue: 200,
        igst: 36,
        cgst: 0,
        sgstUtgst: 0,
        cess: 0,
        carriedForwardFrom: null,
      },
      {
        recipientGstin: '29QAACT7288Q1ZU',
        recipientName: 'Local Buyer',
        invoiceNumber: 'GQ/2627/000003',
        invoiceDate: '2026-12-07',
        invoiceValue: 236,
        placeOfSupply: '29',
        rate: 18,
        taxableValue: 200,
        igst: 0,
        cgst: 18,
        sgstUtgst: 18,
        cess: 0,
        carriedForwardFrom: null,
      },
    ],
    b2cl: [
      {
        invoiceNumber: 'GQ/2627/000005',
        invoiceDate: '2026-12-07',
        invoiceValue: 118000,
        placeOfSupply: '27',
        rate: 18,
        taxableValue: 100000,
        igst: 18000,
        cess: 0,
        carriedForwardFrom: null,
      },
    ],
    b2cs: [
      {
        supplyType: 'INTRA',
        placeOfSupply: '29',
        rate: 18,
        taxableValue: 1150,
        igst: 0,
        cgst: 103.5,
        sgstUtgst: 103.5,
        cess: 0,
      },
    ],
    cdnr: [],
    cdnur: [],
    exemp: [{ supplyType: 'INTRAB2C', nilRated: 0, exempt: 250, nonGst: 0 }],
    hsnB2b: [],
    hsnB2c: [],
    docs: [],
  },
  checklist: [
    {
      code: 'SnapshotlessSales',
      severity: 'Blocking',
      count: 1,
      samples: ['GQ/2627/000015'],
    },
    {
      code: 'PeriodNotEnded',
      severity: 'Blocking',
      count: 1,
      samples: ['2026-12-31'],
    },
    {
      code: 'RefusedSupplyTypes',
      severity: 'Info',
      count: 1,
      samples: ['GQ/2627/000015'],
    },
  ],
};

async function setupGstr1(page: Page) {
  await mockExternalRequests(page, { authenticated: true, locale: 'en-IN' });
  await page.route(/\/api\/gst-returns\/[^/]+\/[^/]+\/gstr1$/, (route) => {
    const match = /\/api\/gst-returns\/([^/]+)\/([^/]+)\/gstr1$/.exec(route.request().url());
    const period = match ? decodeURIComponent(match[2]) : '2026-12';
    return route.fulfill({ json: { ...SAMPLE_SUMMARY, period } });
  });
}

test('renders compact period picker, collapsible checklist, and section tabs cleanly', async ({
  page,
}, testInfo) => {
  await setupGstr1(page);
  await page.goto('/reports/gst/gstr1?type=gstr1&period=2026-12');

  await expect(page.getByRole('heading', { name: 'GSTR-1' })).toBeVisible();
  await expect(page.getByText('GQ/2627/000004')).toBeVisible();
  await expect(page.getByRole('tab', { name: /^B2B\b/ })).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByRole('button', { name: 'Mark Prepared' })).toBeDisabled();

  const screenshotDir = process.env['GSTR1_SCREENSHOT_DIR'];
  const project = testInfo.project.name;

  if (screenshotDir) {
    await page.screenshot({
      path: join(screenshotDir, `gstr1-${project}-light.png`),
      fullPage: true,
    });
  }

  await page.getByRole('button', { name: 'Choose return period' }).click();
  await expect(page.getByRole('group', { name: 'Select GST return period' }).last()).toBeVisible();

  if (screenshotDir && project === 'chromium-desktop') {
    await page.screenshot({
      path: join(screenshotDir, `gstr1-${project}-popover.png`),
    });
  }

  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Hide details' }).click();
  await expect(page.getByText('Open Offline Reconciliation')).toHaveCount(0);

  if (screenshotDir && project === 'chromium-desktop') {
    await page.screenshot({
      path: join(screenshotDir, `gstr1-${project}-collapsed.png`),
    });
  }

  await page.getByRole('button', { name: 'Show details' }).click();
  await expect(page.getByRole('link', { name: 'Open Offline Reconciliation' })).toBeVisible();

  await page.getByRole('tab', { name: /B2CL/ }).click();
  await expect(page.getByText('GQ/2627/000005')).toBeVisible();

  const hasOverflow = await page.evaluate(
    () => document.documentElement.scrollWidth > document.documentElement.clientWidth,
  );
  expect(hasOverflow).toBe(false);

  if (screenshotDir && project === 'chromium-desktop') {
    await page.evaluate(() => {
      document.documentElement.setAttribute('data-theme', 'dark');
    });
    await page.waitForTimeout(250);
    await page.screenshot({
      path: join(screenshotDir, `gstr1-${project}-dark.png`),
      fullPage: true,
    });
  }
});
