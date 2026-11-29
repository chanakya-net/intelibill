import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'admin-invitation.spec.ts',
  outputDir: process.env['LICENSING_STACK_ARTIFACTS'] + '/admin-invitation-browser',
  workers: 1,
  retries: 0,
  timeout: 120_000,
  reporter: 'list',
  use: {
    browserName: 'chromium',
    trace: 'off',
    screenshot: 'off',
    video: 'off',
  },
});
