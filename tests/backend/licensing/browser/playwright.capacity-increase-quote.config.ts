import { defineConfig } from '@playwright/test';

const evidence = process.env['CAPACITY_INCREASE_QUOTE_EVIDENCE_DIR'];
if (!evidence) throw new Error('Set CAPACITY_INCREASE_QUOTE_EVIDENCE_DIR.');

export default defineConfig({
  testMatch: 'capacity-increase-quote-change.spec.ts',
  outputDir: evidence + '/playwright',
  workers: 1,
  retries: 0,
  timeout: 100_000,
  reporter: 'list',
  use: {
    browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off',
    actionTimeout: 12_000, navigationTimeout: 30_000,
  },
});
