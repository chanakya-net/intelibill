import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'slot-assignment.spec.ts', outputDir: process.env['SLOT_ASSIGNMENT_EVIDENCE_DIR'] + '/playwright',
  workers: 1, retries: 0, timeout: 100_000, reporter: 'list',
  use: { browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off', actionTimeout: 12_000 },
});
