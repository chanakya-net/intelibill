import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'mfa-enrollment.spec.ts',
  outputDir: process.env['MFA_ENROLLMENT_ARTIFACTS'] + '/browser',
  workers: 1,
  retries: 0,
  timeout: 90_000,
  reporter: 'list',
  use: {
    browserName: 'chromium',
    trace: 'off',
    screenshot: 'off',
    video: 'off',
  },
});
