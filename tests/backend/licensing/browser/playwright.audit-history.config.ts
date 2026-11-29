import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'audit-history.spec.ts',
  outputDir: process.env['AUDIT_HISTORY_ARTIFACTS'] + '/browser',
  workers: 1,
  retries: 0,
  timeout: 90_000,
  reporter: 'list',
  use: { browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off' },
});
