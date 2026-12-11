import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

import { Generator, type Config, type Filesystem } from '@angular/service-worker/config';
import { describe, expect, it } from 'vitest';

/**
 * The worker configuration is compiled by Angular's own generator, the one `ng build` runs, so the
 * assertions read the manifest the production worker would load rather than the glob strings.
 */

const frontendRoot = join(import.meta.dir, '..', '..');
const config = JSON.parse(readFileSync(join(frontendRoot, 'ngsw-config.json'), 'utf8')) as Config;

const BUILT_FILES: Readonly<Record<string, string>> = {
  '/index.html': '<!doctype html><base href="/">',
  '/index.csr.html': '<!doctype html><base href="/">',
  '/main-ABC123.js': 'main',
  '/chunk-DEF456.js': 'chunk',
  '/styles-GHI789.css': 'body{}',
  '/favicon.ico': 'ico',
  '/manifest.webmanifest': '{}',
  '/assets/i18n/en-IN.json': '{}',
  '/fonts/inter.woff2': 'font',
  '/media/primeicons-ABC.woff2': 'icon font',
  '/media/primeicons-ABC.ttf': 'legacy icon font',
  '/icons/icon-192.png': 'png',
  '/illustrations/auth-bud.svg': 'svg',
};

class MemoryFilesystem implements Filesystem {
  async list(dir: string): Promise<string[]> {
    const prefix = dir.endsWith('/') ? dir : `${dir}/`;
    return Object.keys(BUILT_FILES).filter((file) => file.startsWith(prefix));
  }

  async read(file: string): Promise<string> {
    return BUILT_FILES[file] ?? '';
  }

  async hash(file: string): Promise<string> {
    return createHash('sha1').update(BUILT_FILES[file] ?? '').digest('hex');
  }

  async write(): Promise<void> {}
}

interface GeneratedManifest {
  readonly assetGroups: readonly { name: string; installMode: string; urls: string[]; patterns: string[] }[];
  readonly dataGroups?: readonly { name: string; patterns: string[] }[];
  readonly navigationUrls: readonly { positive: boolean; regex: string }[];
}

async function generate(): Promise<GeneratedManifest> {
  return (await new Generator(new MemoryFilesystem(), '/').process(config)) as GeneratedManifest;
}

const PROTECTED_URLS = [
  '/api/customers',
  '/api/sales',
  '/api/bank-accounts',
  // Offline correctness: a stale snapshot, lease or sync verdict would bill against the wrong state.
  '/api/ping',
  '/api/sales/offline-snapshot/stream',
  '/api/sales/invoice-leases/reserve',
  '/api/sales/offline-sync',
  '/api/items/stream',
  '/api/reports/export.json',
  '/api/x/y?z=1',
  '/hubs/products/negotiate',
];

/** Data groups are tested against the absolute request URL; both forms are checked. */
function candidates(path: string): string[] {
  return [path, `https://shop.test${path}`];
}

/** Mirrors the worker's navigation test: path without query, every include, no exclude. */
function isNavigationUrl(manifest: GeneratedManifest, path: string): boolean {
  const bare = path.replace(/[?#].*$/, '');
  const include = manifest.navigationUrls.filter((rule) => rule.positive).map((rule) => new RegExp(rule.regex));
  const exclude = manifest.navigationUrls.filter((rule) => !rule.positive).map((rule) => new RegExp(rule.regex));
  return include.some((regex) => regex.test(bare)) && !exclude.some((regex) => regex.test(bare));
}

// eslint-disable-next-line max-lines-per-function -- Keep test registration order and the shared suite scope intact.
describe('ngsw-config.json', () => {
  it('protected_api_not_in_generated_data_groups', async () => {
    const manifest = await generate();

    for (const group of manifest.dataGroups ?? []) {
      for (const pattern of group.patterns) {
        const regex = new RegExp(pattern);
        for (const url of PROTECTED_URLS.flatMap(candidates)) {
          expect(regex.test(url), `${group.name} must not match ${url}`).toBe(false);
        }
      }
    }
  });

  it('never lists or matches a protected URL in an asset group', async () => {
    const manifest = await generate();

    for (const group of manifest.assetGroups) {
      expect(group.urls.filter((url) => url.startsWith('/api/') || url.startsWith('/hubs/'))).toEqual([]);
      for (const pattern of group.patterns) {
        const regex = new RegExp(pattern);
        for (const url of PROTECTED_URLS.flatMap(candidates)) {
          expect(regex.test(url), `${group.name} must not match ${url}`).toBe(false);
        }
      }
    }
  });

  it('keeps the app shell and its assets available to the worker', async () => {
    const manifest = await generate();
    const listed = manifest.assetGroups.flatMap((group) => group.urls);

    for (const file of [
      '/index.html',
      '/main-ABC123.js',
      '/chunk-DEF456.js',
      '/styles-GHI789.css',
      '/favicon.ico',
      '/manifest.webmanifest',
      '/assets/i18n/en-IN.json',
      '/fonts/inter.woff2',
      '/icons/icon-192.png',
    ]) {
      expect(listed, file).toContain(file);
    }
  });

  it('never answers a navigation to a protected path with the app shell', async () => {
    const manifest = await generate();

    expect(isNavigationUrl(manifest, '/sales/new')).toBe(true);
    expect(isNavigationUrl(manifest, '/customers/42?tab=ledger')).toBe(true);
    expect(isNavigationUrl(manifest, '/api/customers')).toBe(false);
    expect(isNavigationUrl(manifest, '/api/sales/123/document')).toBe(false);
    expect(isNavigationUrl(manifest, '/hubs/products')).toBe(false);
    // Angular's own exclusions are kept: files and harness-style `__` paths.
    expect(isNavigationUrl(manifest, '/assets/i18n/en-IN.json')).toBe(false);
    expect(isNavigationUrl(manifest, '/__harness')).toBe(false);
  });

  it('prefetches everything an offline device needs in the full manifest ' +
    '(src/frontend/intelibill/architecture_doc/architecture.md § Offline Pack)', async () => {
    const manifest = await generate();
    const prefetched = manifest.assetGroups.filter((group) => group.installMode === 'prefetch').flatMap((group) => group.urls);

    for (const file of [
      '/index.html',
      '/main-ABC123.js',
      '/chunk-DEF456.js',
      '/styles-GHI789.css',
      '/assets/i18n/en-IN.json',
      '/fonts/inter.woff2',
      '/media/primeicons-ABC.woff2',
      '/icons/icon-192.png',
      '/illustrations/auth-bud.svg',
    ]) {
      expect(prefetched, file).toContain(file);
    }
    // Formats a browser never asks for when it has WOFF2 stay out of the download.
    expect(prefetched).not.toContain('/media/primeicons-ABC.ttf');
  });
});
