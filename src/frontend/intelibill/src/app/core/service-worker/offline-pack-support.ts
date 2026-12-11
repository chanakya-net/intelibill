import { InjectionToken } from '@angular/core';
import type { SwUpdate, VersionEvent } from '@angular/service-worker';
import type { OfflinePackStatus } from '../storage/offline-pack-status.storage';

export interface OfflinePackEnvironment {
  readonly caches: CacheStorage | null;
  readonly serviceWorker: ServiceWorkerContainer | null;
  readonly storage: StorageManager | null;
  readonly fetch: (input: string, init?: RequestInit) => Promise<Response>;
  /** The document base the app's files resolve against. */
  readonly baseUrl: () => string;
  readonly now: () => number;
  readonly delay: (ms: number) => Promise<void>;
}

export const OFFLINE_PACK_ENVIRONMENT = new InjectionToken<OfflinePackEnvironment>('OFFLINE_PACK_ENVIRONMENT', {
  providedIn: 'root',
  factory: () => ({
    caches: typeof caches === 'undefined' ? null : caches,
    serviceWorker: typeof navigator !== 'undefined' && 'serviceWorker' in navigator ? navigator.serviceWorker : null,
    storage: typeof navigator !== 'undefined' && navigator.storage ? navigator.storage : null,
    fetch: (input, init) => fetch(input, init),
    baseUrl: () => document.baseURI,
    now: () => Date.now(),
    delay: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
  }),
});

/** Free storage the device needs before the pack is downloaded: the pack (~7.5 MB raw) plus room for data. */
export const OFFLINE_PACK_MIN_FREE_BYTES = 25 * 1024 * 1024;
/** How long enabling waits for the worker to download and verify the pack (a slow 3G link needs about a minute). */
export const OFFLINE_PACK_READY_TIMEOUT_MS = 180_000;
/** How often enabling looks at the worker's caches while it downloads. */
export const OFFLINE_PACK_POLL_MS = 1_000;
/** How long an update check may take before it is given up (the worker may not be installed yet). */
export const OFFLINE_PACK_CHECK_TIMEOUT_MS = 60_000;
/** How long enabling waits for a worker it had to register itself to take control of the page. */
export const OFFLINE_PACK_CONTROL_TIMEOUT_MS = 30_000;

export type OfflinePackFailure = 'STORAGE_LOW' | 'INSTALL_FAILED' | 'TIMEOUT' | 'UNREACHABLE';

export type OfflinePackPrepareResult =
  | { readonly ok: true; readonly skipped: true }
  | {
      readonly ok: true;
      readonly skipped: false;
      readonly status: OfflinePackStatus;
      /**
       * The pack is on the device, but this tab runs an earlier build than the one installed (a newer
       * build was deployed): its files not yet loaded are not in the pack until the update is applied.
       */
      readonly reloadRequired: boolean;
    }
  | { readonly ok: false; readonly failure: OfflinePackFailure };

export interface FullManifest {
  readonly hash: string;
  readonly buildId: string | null;
  /** Every file of every prefetched group, by the cache Angular's worker files it under. */
  readonly groups: readonly { readonly name: string; readonly urls: readonly string[] }[];
}

export interface OfflinePackVerification {
  readonly complete: boolean;
  readonly missing: readonly string[];
  readonly manifest: FullManifest;
}

export interface ManifestJson {
  readonly appData?: { readonly buildId?: unknown };
  readonly assetGroups?: readonly { readonly name?: unknown; readonly installMode?: unknown; readonly urls?: unknown }[];
}

export function withTimeout<T>(promise: Promise<T>, ms: number): Promise<T | null> {
  return new Promise<T | null>((resolve) => {
    const timer = setTimeout(() => resolve(null), ms);
    promise.then(
      (value) => {
        clearTimeout(timer);
        resolve(value);
      },
      () => {
        clearTimeout(timer);
        resolve(null);
      },
    );
  });
}

export function toFullManifest(manifest: ManifestJson, hash: string): FullManifest {
  const groups = (manifest.assetGroups ?? [])
    .filter(
      (group) =>
        group.installMode === 'prefetch' && typeof group.name === 'string' && Array.isArray(group.urls),
    )
    .map((group) => ({
      name: group.name as string,
      urls: (group.urls as unknown[]).filter((url): url is string => typeof url === 'string'),
    }));
  const buildId = typeof manifest.appData?.buildId === 'string' ? manifest.appData.buildId : null;
  return { hash, buildId, groups };
}

/** Angular's worker after a failed install: it serves tabs it has not seen from the network. */
export function isDegraded(driverState: string | null): boolean {
  return driverState === 'EXISTING_CLIENTS_ONLY' || driverState === 'SAFE_MODE';
}

/** True when a version change only switched between the full and lite manifests of one build. */
export function isSameBuild(event: Extract<VersionEvent, { type: 'VERSION_READY' }>): boolean {
  const current = (event.currentVersion.appData as { buildId?: unknown } | undefined)?.buildId;
  const latest = (event.latestVersion.appData as { buildId?: unknown } | undefined)?.buildId;
  return typeof current === 'string' && current === latest;
}

export function activateSameBuild(swUpdate: SwUpdate | null): Promise<boolean | null> | undefined {
  // Only the subscription to this worker can supply a VERSION_READY event.
  if (swUpdate) return withTimeout(swUpdate.activateUpdate(), OFFLINE_PACK_CHECK_TIMEOUT_MS);
  return undefined;
}
