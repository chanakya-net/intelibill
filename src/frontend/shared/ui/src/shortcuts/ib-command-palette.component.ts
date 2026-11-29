import { A11yModule } from '@angular/cdk/a11y';
import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { LucideDynamicIcon, LucideSearch, LucideX } from '@lucide/angular';

import { IbKbdComponent } from './ib-kbd.component';
import type { IbCommandItem } from './ib-shortcut.models';
import { IbShortcutRegistryService } from './ib-shortcut-registry.service';

interface CommandEntry {
  item: IbCommandItem;
  flatIndex: number;
}

interface CommandGroup {
  group: string;
  items: CommandEntry[];
}

@Component({
  selector: 'ib-command-palette',
  standalone: true,
  imports: [A11yModule, IbKbdComponent, LucideDynamicIcon, LucideSearch, LucideX],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ib-command-palette.component.html',
})
export class IbCommandPaletteComponent {
  protected readonly registry = inject(IbShortcutRegistryService);
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');
  private readonly listEl = viewChild<ElementRef<HTMLElement>>('listEl');

  readonly ariaLabel = input('');
  readonly placeholder = input('');
  readonly emptyLabel = input('');
  readonly closeLabel = input('');
  readonly hintSelect = input('');
  readonly hintClose = input('');

  readonly query = signal('');
  readonly activeIndex = signal(0);
  private ignoreHoverUntil = 0;

  readonly filteredItems = computed<IbCommandItem[]>(() => {
    const term = this.query().trim().toLowerCase();
    const all = this.registry.commands();
    if (!term) {
      return all;
    }
    return all.filter((item) => {
      const haystack = [item.label, item.group, ...(item.keywords ?? [])].join(' ').toLowerCase();
      return haystack.includes(term);
    });
  });

  readonly groupedResults = computed<CommandGroup[]>(() => {
    const map = new Map<string, IbCommandItem[]>();
    for (const item of this.filteredItems()) {
      const bucket = map.get(item.group) ?? [];
      bucket.push(item);
      map.set(item.group, bucket);
    }
    let flatIndex = 0;
    return Array.from(map.entries()).map(([group, groupItems]) => ({
      group,
      items: groupItems.map((item) => ({ item, flatIndex: flatIndex++ })),
    }));
  });

  readonly orderedItems = computed<IbCommandItem[]>(() =>
    this.groupedResults().flatMap((section) => section.items.map((entry) => entry.item)),
  );

  constructor() {
    effect(() => {
      if (this.registry.paletteOpen()) {
        this.query.set('');
        this.activeIndex.set(0);
        queueMicrotask(() => {
          this.searchInput()?.nativeElement.focus();
          const container = this.listEl()?.nativeElement;
          if (container) {
            container.scrollTop = 0;
          }
        });
      }
    });
  }

  onQueryInput(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.query.set(target.value);
    this.activeIndex.set(0);
    this.scrollActiveIntoView(0);
  }

  onItemPointerMove(index: number): void {
    if (Date.now() < this.ignoreHoverUntil || this.activeIndex() === index) {
      return;
    }
    this.activeIndex.set(index);
  }

  onKeydown(event: KeyboardEvent): void {
    const list = this.orderedItems();
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (list.length > 0) {
        const next = (this.activeIndex() + 1) % list.length;
        this.moveActiveByKeyboard(next);
      }
      return;
    }
    if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (list.length > 0) {
        const next = (this.activeIndex() - 1 + list.length) % list.length;
        this.moveActiveByKeyboard(next);
      }
      return;
    }
    if (event.key === 'Home') {
      if (list.length > 0 && event.target !== this.searchInput()?.nativeElement) {
        event.preventDefault();
        this.moveActiveByKeyboard(0);
      }
      return;
    }
    if (event.key === 'End') {
      if (list.length > 0 && event.target !== this.searchInput()?.nativeElement) {
        event.preventDefault();
        this.moveActiveByKeyboard(list.length - 1);
      }
      return;
    }
    if (event.key === 'Enter') {
      const target = event.target as HTMLElement | null;
      if (target?.dataset['cmdkClose'] === 'true') {
        return;
      }
      const selected = list[this.activeIndex()];
      if (selected) {
        event.preventDefault();
        this.execute(selected);
      }
    }
  }

  execute(item: IbCommandItem): void {
    this.registry.closePalette();
    item.run();
  }

  onBackdropClick(event: MouseEvent): void {
    if (event.target === event.currentTarget) {
      this.registry.closePalette();
    }
  }

  private moveActiveByKeyboard(nextIndex: number): void {
    this.ignoreHoverUntil = Date.now() + 250;
    this.activeIndex.set(nextIndex);
    this.scrollActiveIntoView(nextIndex);
  }

  private scrollActiveIntoView(index: number): void {
    queueMicrotask(() => {
      const container = this.listEl()?.nativeElement;
      if (!container) {
        return;
      }
      if (index === 0) {
        container.scrollTop = 0;
        return;
      }
      const target = container.querySelector<HTMLElement>(`[data-cmd-index="${index}"]`);
      if (!target) {
        return;
      }
      if (typeof target.scrollIntoView === 'function') {
        target.scrollIntoView({ block: 'nearest' });
      }
    });
  }
}
