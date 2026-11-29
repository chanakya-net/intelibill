import { isAbsolute } from 'node:path';
import { defineConfig } from '@playwright/test';

const evidence = process.env['BillingInvitationB_EVIDENCE'];
if (!evidence || !isAbsolute(evidence)) throw new Error('BillingInvitationB_EVIDENCE must name an absolute private directory.');

export default defineConfig({
  testMatch: 'billing-manager-removal.spec.ts',
  outputDir: evidence + '/browser',
  workers: 1,
  retries: 0,
  timeout: 120_000,
  reporter: 'list',
  expect: { timeout: 15_000 },
  use: { browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off', actionTimeout: 15_000, navigationTimeout: 30_000 },
});
