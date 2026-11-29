import { defineConfig } from '@playwright/test';

const evidence = process.env['ENFORCEMENT_ACCEPTANCE_BROWSER_EVIDENCE'];
if (!evidence) throw new Error('Set ENFORCEMENT_ACCEPTANCE_BROWSER_EVIDENCE.');

export default defineConfig({
  testMatch: 'enforcement-acceptance.spec.ts',
  outputDir: evidence + '/playwright',
  workers: 1,
  retries: 0,
  timeout: 120_000,
  reporter: 'list',
  use: {
    browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off',
    actionTimeout: 12_000, navigationTimeout: 30_000,
  },
});
