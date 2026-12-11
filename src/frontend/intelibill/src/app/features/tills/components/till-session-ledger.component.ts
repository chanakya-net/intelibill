import { CurrencyPipe, DatePipe } from '@angular/common';
import {
  type ElementRef,
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { IbPaginationComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { tillPurposeLabel } from '../services/till-labels';
import { TillSessionLedger } from '../services/till-session-ledger';

@Component({
  selector: 'app-till-session-ledger',
  imports: [CurrencyPipe, DatePipe, IbPaginationComponent, RouterLink, TranslocoPipe],
  templateUrl: './till-session-ledger.component.html',
  styleUrl: './till-session-ledger.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TillSessionLedgerComponent {
  readonly ledger = inject(TillSessionLedger);
  readonly purposeLabel = tillPurposeLabel;
  private readonly viewport = viewChild.required<ElementRef<HTMLElement>>('viewport');

  // Keep page boundaries stable while navigating. Remeasure when another collection becomes visible.
  private readonly visibleCollection = computed(() => this.ledger.entries()?.items.length ? this.ledger.tab() : null);

  readonly range = computed(() => {
    const entries = this.ledger.entries();
    if (!entries || !entries.items.length) return { start: 0, end: 0, total: entries?.totalCount ?? 0 };
    const start = (entries.page - 1) * entries.pageSize + 1;
    return { start, end: start + entries.items.length - 1, total: entries.totalCount };
  });

  constructor() {
    afterRenderEffect({
      read: (onCleanup) => {
        if (!this.visibleCollection() || typeof ResizeObserver === 'undefined') return;
        const viewport = this.viewport().nativeElement;
        const observer = new ResizeObserver(([entry]) => {
          if (entry && entry.contentRect.height > 0) this.fitRows(viewport, entry.contentRect.height);
        });
        observer.observe(viewport);
        onCleanup(() => observer.disconnect());
      },
    });
  }

  private fitRows(viewport: HTMLElement, height: number): void {
    const rows = viewport.querySelectorAll<HTMLElement>('.tills-audit__item');
    if (!rows.length) return;

    let used = 0;
    let count = 0;
    for (const row of rows) {
      const rowHeight = row.getBoundingClientRect().height;
      if (rowHeight <= 0) return;
      if (used + rowHeight > height) break;
      used += rowHeight;
      count++;
    }
    if (count === rows.length) {
      const averageHeight = used / count;
      count += Math.floor((height - used) / averageHeight);
    }
    // TillReadService accepts page sizes from 1 to 100.
    void this.ledger.resize(Math.max(1, Math.min(100, count)));
  }
}
