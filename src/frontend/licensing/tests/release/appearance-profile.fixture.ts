import { execFile } from 'node:child_process';
import { access } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { promisify } from 'node:util';
import { test as base, type BrowserContext, type Page } from '@playwright/test';
import { startStaticServer } from './static-server';

const run = promisify(execFile);
const licensingWorkspace = resolve(__dirname, '../..');
const adminDist = resolve(licensingWorkspace, 'dist/ADMIN/browser');
const merchantWorkspace = resolve(licensingWorkspace, '../intelibill');
const merchantDist = resolve(merchantWorkspace, 'dist/INVENTORY/browser');
const APP_HEADER = 'x-intelibill-app';

export type SameOriginApp = 'merchant' | 'licensing';

export interface AppearanceProfileFixture {
  readonly origin: string;
  openAppPage(context: BrowserContext, app: SameOriginApp): Promise<Page>;
}

async function buildBundle(workspace: string, app: SameOriginApp): Promise<void> {
  try {
    await run('bun', ['run', 'build'], {
      cwd: workspace,
      timeout: 180_000,
      maxBuffer: 10 * 1024 * 1024,
    });
  } catch (error) {
    const detail = error instanceof Error ? error.message : String(error);
    throw new Error(`Failed to build ${app} bundle for same-origin appearance verification: ${detail}`, { cause: error });
  }
}

async function withAppearanceProfileFixture(
  licensingBundle: 'prebuilt' | 'build',
  use: (fixture: AppearanceProfileFixture) => Promise<void>,
): Promise<void> {
  if (licensingBundle === 'build') {
    await buildBundle(licensingWorkspace, 'licensing');
  }
  await access(join(adminDist, 'index.html'));
  await buildBundle(merchantWorkspace, 'merchant');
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

interface AppearanceProfileWorkerFixtures {
  licensingBundle: 'prebuilt' | 'build';
  appearanceProfile: AppearanceProfileFixture;
}

export const appearanceTest = base.extend<Record<never, never>, AppearanceProfileWorkerFixtures>({
  licensingBundle: ['prebuilt', { scope: 'worker', option: true }],
  appearanceProfile: [
    async ({ licensingBundle }, use) => withAppearanceProfileFixture(licensingBundle, use),
    { scope: 'worker', timeout: 240_000 },
  ],
});
