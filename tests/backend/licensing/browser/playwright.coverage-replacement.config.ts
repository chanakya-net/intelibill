import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'coverage-replacement.spec.ts', outputDir: process.env['COVERAGE_REPLACEMENT_EVIDENCE_DIR'] + '/playwright',
  workers: 1, retries: 0, timeout: 100_000, reporter: 'list',
  use: { browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off', actionTimeout: 12_000 },
});
