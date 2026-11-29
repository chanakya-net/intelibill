import { join } from 'node:path';
import { defineConfig } from '@playwright/test';

const scratch = process.env['INVOICE_ATTACHMENT_TEMPORARY'];
if (!scratch) throw new Error('Set INVOICE_ATTACHMENT_TEMPORARY.');

export default defineConfig({
  testMatch: 'invoice-attachment-billing-document.spec.ts',
  outputDir: join(scratch, 'playwright'),
  forbidOnly: true,
  workers: 1,
  retries: 0,
  timeout: 120_000,
  reporter: 'list',
  use: {
    browserName: 'chromium',
    trace: 'off',
    screenshot: 'off',
    video: 'off',
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
  },
});
