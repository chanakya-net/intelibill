import { createHash } from 'node:crypto';
import { Generator, type Config, type Filesystem } from '@angular/service-worker/config';

const BUILT_FILES: Readonly<Record<string, string>> = {
  '/index.html': '<!doctype html><base href="/"><script src="main-ABC123.js"></script>',
  '/index.csr.html': '<!doctype html><base href="/">',
  '/main-ABC123.js': 'main',
  '/chunk-SALES02.js': 'lazy sales chunk',
  '/styles-GHI789.css': 'body{}',
  '/favicon.ico': 'ico',
  '/manifest.webmanifest': '{}',
  '/assets/i18n/en-IN.json': '{}',
  '/fonts/manrope-400.woff2': 'font',
  '/icons/icon-192x192.png': 'png',
};

export const PACK = [
  '/favicon.ico',
  '/index.csr.html',
  '/index.html',
  '/manifest.webmanifest',
  '/main-ABC123.js',
  '/chunk-SALES02.js',
  '/styles-GHI789.css',
  '/assets/i18n/en-IN.json',
  '/fonts/manrope-400.woff2',
  '/icons/icon-192x192.png',
].sort();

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

/** What `scripts/finalize-service-worker.mjs` publishes for the build above. */
export async function manifests(config: Config): Promise<{ full: object; lite: object }> {
  const generated = (await new Generator(new MemoryFilesystem(), '/').process(config)) as Record<string, unknown>;
  const appData = { buildId: 'build-1' };
  return {
    full: { ...generated, appData: { ...appData, offlinePack: 'full' } },
    lite: {
      ...generated,
      appData: { ...appData, offlinePack: 'lite' },
      assetGroups: [],
      hashTable: {},
      navigationRequestStrategy: 'freshness',
    },
  };
}

/** Serve the full and lite manifests along with the built assets. */
export function manifestServer(
  workerUrl: string,
  full: object,
  lite: object,
  requests: string[],
  network: { online: boolean; liteStatus: number },
) {
  const serverFetch = async (input: Request | string): Promise<Response> => {
    const url = new URL(typeof input === 'string' ? input : input.url, workerUrl);
    requests.push(url.pathname);
    if (!network.online) throw new TypeError('Failed to fetch');
    if (url.pathname === '/ngsw.json') return Response.json(full);
    if (url.pathname === '/ngsw-lite.json') {
      return network.liteStatus === 200 ? Response.json(lite) : new Response('failed', { status: network.liteStatus });
    }
    const body = BUILT_FILES[url.pathname];
    return body === undefined ? new Response('missing', { status: 404 }) : new Response(body);
  };
  return serverFetch;
}
