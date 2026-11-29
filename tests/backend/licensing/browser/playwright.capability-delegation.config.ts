import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'capability-delegation.spec.ts',
  outputDir: process.env['CAPABILITY_DELEGATION_ARTIFACTS'] + '/browser',
  workers: 1,
  retries: 0,
  timeout: 420_000,
  reporter: 'list',
  use: {
    browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off',
    actionTimeout: 10_000, navigationTimeout: 15_000,
  },
});
