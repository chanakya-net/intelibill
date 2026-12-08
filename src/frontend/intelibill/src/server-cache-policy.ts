/**
 * Files at the build root whose name never changes between deployments. A browser must revalidate
 * them on every load: `index.html` names the hashed bundles, and the worker files decide which
 * version runs. `ngsw-worker.js` imports `ngsw-angular-worker.js` through the HTTP cache, so a
 * year-long copy of it would keep an older Angular worker running.
 */
const REVALIDATED_ROOT_FILES: ReadonlySet<string> = new Set([
  'index.html',
  'index.csr.html',
  'ngsw.json',
  // The manifest the worker reads instead of ngsw.json on a device without offline billing.
  'ngsw-lite.json',
  'ngsw-worker.js',
  'ngsw-angular-worker.js',
  'safety-worker.js',
  'worker-basic.min.js',
  'manifest.webmanifest',
]);

/**
 * Copied from `public/assets/` under the same name in every build, so their content changes while
 * their URL does not. The translation files are here: a year-long copy would leave a new build
 * reading the previous build's translations, showing raw keys for every string added since.
 */
const REVALIDATED_FOLDER = 'assets/';

/** The Cache-Control for a file under the browser build folder, or null for the static default. */
export function cacheControlFor(relativePath: string): string | null {
  const normalized = relativePath.replaceAll('\\', '/');
  const revalidated = REVALIDATED_ROOT_FILES.has(normalized) || normalized.startsWith(REVALIDATED_FOLDER);
  return revalidated ? 'no-cache' : null;
}
