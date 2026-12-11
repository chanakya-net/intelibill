import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { sameOwner } from '../../../core/context/shop-scope';
import { TillContextService } from './till-context.service';
import type { TillSessionDetail } from './till.models';
import { TillService } from './till.service';

type AuditTab = 'movements' | 'sources';

@Injectable()
export class TillSessionLedger {
  private readonly api = inject(TillService);
  private readonly context = inject(TillContextService);
  private generation = 0;
  private pageSize = 5;
  private requestedPage = 1;
  private requestedTab: AuditTab = 'movements';
  readonly selectedId = signal('');
  readonly detail = signal<TillSessionDetail | null>(null);
  readonly tab = signal<AuditTab>('movements');
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly entries = computed(() => this.detail()?.[this.tab()]);

  select(id: string): Promise<void> {
    if (id !== this.selectedId()) {
      ++this.generation;
      this.loading.set(false);
      this.failed.set(false);
      this.detail.set(null);
      this.selectedId.set(id);
      this.requestedTab = 'movements';
      this.tab.set('movements');
    }
    return this.changePage(1);
  }

  changeTab(tab: AuditTab): Promise<void> {
    this.requestedTab = tab;
    if (this.detail()?.[tab].page === 1 && !this.loading()) {
      this.requestedPage = 1;
      this.tab.set(tab);
      this.failed.set(false);
      return Promise.resolve();
    }
    return this.changePage(1);
  }

  resize(size: number): Promise<void> {
    if (size === this.pageSize) return Promise.resolve();
    const firstIndex = (this.requestedPage - 1) * this.pageSize;
    this.pageSize = size;
    return this.changePage(Math.floor(firstIndex / size) + 1);
  }

  async changePage(page: number): Promise<void> {
    this.requestedPage = page;
    await this.refresh();
  }

  async refresh(): Promise<void> {
    const id = this.selectedId();
    const owner = this.context.owner();
    if (!id || !owner) return;
    const generation = ++this.generation;
    const tab = this.requestedTab;
    const current = () => generation === this.generation && sameOwner(owner, this.context.owner());
    this.loading.set(true);
    this.failed.set(false);
    try {
      const detail = await firstValueFrom(this.api.detail(id, this.requestedPage, this.pageSize));
      if (!current()) return;
      const entries = detail[tab];
      const lastPage = Math.max(1, Math.ceil(entries.totalCount / entries.pageSize));
      if (entries.page > lastPage) {
        await this.changePage(lastPage);
        return;
      }
      this.detail.set(detail);
      this.tab.set(tab);
    } catch {
      if (current()) this.failed.set(true);
    } finally {
      if (current()) this.loading.set(false);
    }
  }
}
