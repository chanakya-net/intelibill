import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: 'catalogue-publication.spec.ts',
  outputDir: process.env['CATALOGUE_PUBLICATION_EVIDENCE'] + '/browser',
  workers: 1,
  retries: 0,
  timeout: 240_000,
  reporter: 'list',
  use: {
    browserName: 'chromium', trace: 'off', screenshot: 'off', video: 'off',
    actionTimeout: 10_000, navigationTimeout: 20_000,
  },
});
