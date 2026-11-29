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

interface CommandGroup {
  group: string;
  items: { item: IbCommandItem; flatIndex: number }[];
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

  readonly ariaLabel = input('');
  readonly placeholder = input('');
  readonly emptyLabel = input('');
  readonly closeLabel = input('');
  readonly hintSelect = input('');
  readonly hintClose = input('');

  readonly query = signal('');
  readonly activeIndex = signal(0);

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
    const map = new Map<string, CommandGroup['items']>();
    const items = this.filteredItems();
    items.forEach((item, flatIndex) => {
      const bucket = map.get(item.group) ?? [];
      bucket.push({ item, flatIndex });
      map.set(item.group, bucket);
    });
    return Array.from(map.entries()).map(([group, groupItems]) => ({ group, items: groupItems }));
  });

  constructor() {
    effect(() => {
      if (this.registry.paletteOpen()) {
        this.query.set('');
        this.activeIndex.set(0);
        queueMicrotask(() => this.searchInput()?.nativeElement.focus());
      }
    });
  }

  onQueryInput(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.query.set(target.value);
    this.activeIndex.set(0);
  }

  onKeydown(event: KeyboardEvent): void {
    const list = this.filteredItems();
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (list.length > 0) {
        this.activeIndex.update((index) => (index + 1) % list.length);
      }
      return;
    }
    if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (list.length > 0) {
        this.activeIndex.update((index) => (index - 1 + list.length) % list.length);
      }
      return;
    }
    if (event.key === 'Enter') {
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
}
