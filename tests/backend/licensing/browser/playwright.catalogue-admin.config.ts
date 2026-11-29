import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'catalogue-admin-drafts.spec.ts',
  outputDir: process.env['CATALOGUE_ADMIN_EVIDENCE'] + '/browser',
  workers: 1,
  retries: 0,
  timeout: 240_000,
  reporter: 'list',
  use: {
    browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off',
    actionTimeout: 10_000, navigationTimeout: 15_000,
  },
});
