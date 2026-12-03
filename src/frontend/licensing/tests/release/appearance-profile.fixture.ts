import { execFile } from 'node:child_process';
import { access } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { promisify } from 'node:util';
import { test as base, type BrowserContext, type Page } from '@playwright/test';
import { startStaticServer } from './static-server';

const run = promisify(execFile);
const adminDist = resolve('dist/ADMIN/browser');
const merchantWorkspace = resolve('../intelibill');
const merchantDist = resolve(merchantWorkspace, 'dist/INVENTORY/browser');
const APP_HEADER = 'x-intelibill-app';

export type SameOriginApp = 'merchant' | 'licensing';

export interface AppearanceProfileFixture {
  readonly origin: string;
  openAppPage(context: BrowserContext, app: SameOriginApp): Promise<Page>;
}

async function buildMerchantBundle(): Promise<void> {
  try {
    await run('bun', ['run', 'build'], {
      cwd: merchantWorkspace,
      timeout: 180_000,
      maxBuffer: 10 * 1024 * 1024,
    });
  } catch (error) {
    const detail = error instanceof Error ? error.message : String(error);
    throw new Error(`Failed to build Merchant bundle for same-origin appearance verification: ${detail}`);
  }
}

async function withAppearanceProfileFixture(
  use: (fixture: AppearanceProfileFixture) => Promise<void>,
): Promise<void> {
  await access(join(adminDist, 'index.html'));
  await buildMerchantBundle();
  await access(join(merchantDist, 'index.html'));

  const server = await startStaticServer(adminDist, {
    rootHeader: APP_HEADER,
    roots: {
      licensing: adminDist,
      merchant: merchantDist,
    },
  });

  try {
    await use({
      origin: server.origin,
      async openAppPage(context: BrowserContext, app: SameOriginApp): Promise<Page> {
        const page = await context.newPage();
        await page.setExtraHTTPHeaders({ [APP_HEADER]: app });
        const path = app === 'merchant' ? '/login' : '/auth/sign-in';
        await page.goto(server.origin + path);
        return page;
      },
    });
  } finally {
    await server.close();
  }
}

export const appearanceTest = base.extend<{}, { appearanceProfile: AppearanceProfileFixture }>({
  appearanceProfile: [
    async ({}, use) => withAppearanceProfileFixture(use),
    { scope: 'worker', timeout: 240_000 },
  ],
});
