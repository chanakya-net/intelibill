import { defineConfig } from '@playwright/test';

/**
 * Runs the admin production build in Chromium. `bun run audit:release` builds the admin app first.
 * Most release specs depend only on `dist/ADMIN/browser`; the same-origin appearance profile case
 * in `admin-landing.spec.ts` also builds the Merchant bundle once inside its worker fixture.
 */
export default defineConfig({
  testDir: '.',
  testMatch: ['*.spec.ts'],
  outputDir: '../../test-results/release',
  fullyParallel: false,
  workers: 1,
  forbidOnly: Boolean(process.env['CI']),
  retries: 0,
  timeout: 60_000,
  reporter: [['list']],
  use: {
    browserName: 'chromium',
    locale: 'en-IN',
    timezoneId: 'Asia/Kolkata',
    serviceWorkers: 'allow',
    trace: 'retain-on-failure',
    screenshot: 'off',
    video: 'off',
  },
});
