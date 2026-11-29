import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'admin-sign-in.spec.ts',
  outputDir: process.env['ADMIN_SIGN_IN_ARTIFACTS'] + '/browser',
  workers: 1,
  retries: 0,
  timeout: 120_000,
  reporter: 'list',
  use: { browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off' },
});
