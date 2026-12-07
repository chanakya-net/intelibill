import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'subscription-plan-switch.spec.ts',
  outputDir: process.env['PLAN_SWITCH_EVIDENCE'] + '/playwright',
  workers: 1,
  retries: 0,
  use: { browserName: 'chromium', locale: 'en-IN', timezoneId: 'Asia/Kolkata' },
});
