import { Injectable, effect, inject, signal, untracked } from '@angular/core';

import { AuthService } from '../auth/auth.service';
import { ITEM_ENDPOINTS } from '../auth/auth.constants';
import { ShopContextService } from '../context/shop-context.service';
import { observeShopDataRefusal } from '../context/shop-data-response';
import { withServiceWorkerBypassQuery } from '../service-worker/service-worker-bypass';
import { type ProductCatalogEntry, ProductCatalogIndexedDbService } from '../storage/product-catalog-indexeddb.service';

const CHUNK_SIZE = 50;

interface CatalogSync {
  readonly shopId: string;
  readonly epoch: number;
  readonly updates: Map<string, ProductCatalogEntry>;
  fallback: readonly ProductCatalogEntry[];
}

@Injectable({ providedIn: 'root' })
export class ProductCatalogSyncService {
  private readonly authService = inject(AuthService);
  private readonly catalogDb = inject(ProductCatalogIndexedDbService);
  private readonly shopContext = inject(ShopContextService);

  private activeSync?: CatalogSync;
  private catalogEpoch = -1;
  readonly catalogEntries = signal<readonly ProductCatalogEntry[]>([]);

  constructor() {
    effect(() => {
      const shopId = this.authService.session()?.activeShopId ?? null;
      this.shopContext.scope();
      const restricted = this.shopContext.dataRestricted();
      const epoch = this.shopContext.epoch();
      if (epoch !== this.catalogEpoch || !shopId || restricted) {
        this.activeSync = undefined;
        this.catalogEntries.set([]);
      }
      this.catalogEpoch = epoch;
      if (shopId && !restricted) void this.syncForShop(shopId);
    });
  }

  refresh(): void {
    const shopId = this.authService.session()?.activeShopId ?? null;
    if (shopId && !this.shopContext.dataRestricted()) {
      void this.syncForShop(shopId);
    }
  }

  filterByName(query: string): ProductCatalogEntry[] {
    if (!query || this.shopContext.dataRestricted()) return [];
    const q = query.toLowerCase();
    return this.catalogEntries().filter((e) => e.name.toLowerCase().includes(q));
  }

  filterByBarcode(query: string): ProductCatalogEntry[] {
    if (!query || this.shopContext.dataRestricted()) return [];
    const q = query.toLowerCase();
    return this.catalogEntries().filter((e) => e.barcode.toLowerCase().startsWith(q));
  }

  findByName(name: string): ProductCatalogEntry | undefined {
    if (this.shopContext.dataRestricted()) return undefined;
    return this.catalogEntries().find((e) => e.name === name);
  }

  findByBarcode(barcode: string): ProductCatalogEntry | undefined {
    if (this.shopContext.dataRestricted()) return undefined;
    return this.catalogEntries().find((e) => e.barcode === barcode);
  }

  upsertEntry(entry: ProductCatalogEntry): void {
    if (this.shopContext.dataRestricted()) return;
    const shopId = this.authService.session()?.activeShopId;
    const updated = this.mergeEntries(this.catalogEntries(), new Map([[entry.barcode, entry]]));
    this.catalogEntries.set(updated);

    const sync = this.activeSync;
    if (sync && sync.shopId === shopId && sync.epoch === this.shopContext.epoch()) {
      sync.updates.set(entry.barcode, entry);
    } else if (shopId) {
      void this.catalogDb.saveCatalog(shopId, updated);
    }
  }

  private mergeEntries(
    entries: readonly ProductCatalogEntry[],
    updates: ReadonlyMap<string, ProductCatalogEntry>,
  ): ProductCatalogEntry[] {
    if (!updates.size) return [...entries];
    const pending = new Map(updates);
    const merged = entries.map(entry => {
      const update = pending.get(entry.barcode);
      pending.delete(entry.barcode);
      return update ?? entry;
    });
    return merged.concat([...pending.values()]);
  }

  private beginSync(shopId: string, epoch: number): CatalogSync {
    const previous = this.activeSync;
    const continuing = previous?.shopId === shopId && previous.epoch === epoch;
    const sync: CatalogSync = {
      shopId,
      epoch,
      updates: continuing ? previous.updates : new Map(),
      fallback: continuing ? previous.fallback : (epoch === this.catalogEpoch ? untracked(this.catalogEntries) : []),
    };
    this.activeSync = sync;
    return sync;
  }

  /**
   * Streams the catalog of the shop the tab is in when the sync starts. Every await is followed by a
   * check that the tab is still in that scope: `fetch` is not seen by the HTTP interceptor, so a
   * stream that outlives a switch or sign-out stops itself instead of filing rows under another shop.
   */
  private async syncForShop(shopId: string): Promise<void> {
    const epoch = this.shopContext.epoch();
    const invocation = this.shopContext.scope();
    const sync = this.beginSync(shopId, epoch);
    const scopeMoved = (): boolean =>
      this.activeSync !== sync || this.shopContext.epoch() !== epoch || this.shopContext.dataRestricted();

    try {
      // Load stale cache first so autocomplete works instantly while stream loads
      const cached = await this.catalogDb.getCatalog(shopId);
      if (scopeMoved()) return;
      if (cached.length > 0) {
        sync.fallback = cached;
        this.catalogEntries.set(this.mergeEntries(cached, sync.updates));
      }

      const token = this.authService.getAccessToken();
      if (!token) return;

      // Raw fetch skips the interceptor, so the stream opts out of the worker and the HTTP cache
      // itself: a stored copy would be another identity's catalog.
      const response = await fetch(withServiceWorkerBypassQuery(ITEM_ENDPOINTS.stream), {
        cache: 'no-store',
        headers: { Authorization: `Bearer ${token}` },
      });

      if (scopeMoved()) {
        void response.body?.cancel();
        return;
      }
      if (!response.ok) {
        await observeShopDataRefusal(response, this.shopContext, invocation);
        return;
      }
      if (!response.body) return;

      const entries = await this.readCatalog(response.body, sync, scopeMoved);
      if (!entries.length || scopeMoved()) return;

      const complete = this.mergeEntries(entries, sync.updates);
      this.catalogEntries.set(complete);
      // Subsequent live edits can safely persist this complete catalogue while the save settles.
      this.activeSync = undefined;
      await this.catalogDb.saveCatalog(shopId, complete);
    } catch {
      // Autocomplete is best effort.
    } finally {
      // A later upsert must never save the last partial chunk after an interrupted download.
      if (!scopeMoved()) {
        this.activeSync = undefined;
        const restored = this.mergeEntries(sync.fallback, sync.updates);
        this.catalogEntries.set(restored);
        if (sync.updates.size && sync.fallback.length) {
          // A failed cache write must not turn a background refresh into an unhandled rejection.
          await this.catalogDb.saveCatalog(shopId, restored).catch(() => undefined);
        }
      }
    }
  }

  private async readCatalog(
    body: ReadableStream<Uint8Array>,
    sync: CatalogSync,
    scopeMoved: () => boolean,
  ): Promise<ProductCatalogEntry[]> {
    const reader = body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';
    const accumulated: ProductCatalogEntry[] = [];

    while (true) {
      const { done, value } = await reader.read();
      if (scopeMoved()) {
        void reader.cancel();
        return [];
      }

      if (done) {
        this.appendLastEntry(buffer + decoder.decode(), accumulated);
        return accumulated;
      }

      buffer += decoder.decode(value, { stream: true });
      const lines = buffer.split('\n');
      buffer = lines.pop() ?? '';
      this.applyCatalogLines(lines, accumulated, sync);
    }
  }

  private applyCatalogLines(lines: string[], accumulated: ProductCatalogEntry[], sync: CatalogSync): void {
    for (const line of lines) {
      const trimmed = line.trim();
      if (!trimmed) continue;
      try {
        const entry = JSON.parse(trimmed) as ProductCatalogEntry;
        accumulated.push(entry);

        // Progressive update every CHUNK_SIZE items
        if (accumulated.length % CHUNK_SIZE === 0) {
          this.catalogEntries.set(this.mergeEntries(accumulated, sync.updates));
        }
      } catch {
        // skip malformed lines
      }
    }
  }

  private appendLastEntry(buffer: string, accumulated: ProductCatalogEntry[]): void {
    const remaining = buffer.trim();
    if (remaining) {
      try {
        accumulated.push(JSON.parse(remaining) as ProductCatalogEntry);
      } catch {
        // skip
      }
    }
  }
}
