import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'owner-bootstrap.spec.ts',
  outputDir: process.env['LICENSING_STACK_ARTIFACTS'] + '/owner-bootstrap-browser',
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
