import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { LucideChevronDown } from '@lucide/angular';
import { BrnPopover, BrnPopoverContent } from '@spartan-ng/brain/popover';

let nextAutocompleteId = 0;

@Component({
  selector: 'ib-autocomplete',
  standalone: true,
  imports: [BrnPopover, BrnPopoverContent, LucideChevronDown],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ib-autocomplete.component.html',
})
export class IbAutocompleteComponent {
  readonly options = input<readonly string[]>([]);
  readonly value = input<string | null | undefined>('');
  readonly filterLocally = input(true);
  readonly disabled = input(false);
  readonly listId = input(`ib-autocomplete-list-${++nextAutocompleteId}`);
  readonly ariaLabel = input('');

  readonly selected = output<string>();

  private readonly anchorRef = viewChild<ElementRef<HTMLElement>>('anchor');

  readonly isOpen = signal(false);
  readonly activeIndex = signal(-1);
  readonly panelWidth = signal<number | null>(null);
  private readonly typedQuery = signal<string | null>(null);

  readonly filteredOptions = computed<readonly string[]>(() => {
    const all = this.options();
    if (!this.filterLocally()) {
      return all;
    }
    const raw = (this.typedQuery() ?? this.value() ?? '').trim().toLowerCase();
    if (!raw) {
      return all;
    }
    const exactMatch = all.some((option) => option.toLowerCase() === raw);
    if (exactMatch) {
      return all;
    }
    return all.filter((option) => option.toLowerCase().includes(raw));
  });

  openMenu(): void {
    if (this.disabled()) {
      return;
    }
    this.measureAnchor();
    if (this.filteredOptions().length > 0) {
      this.isOpen.set(true);
    }
  }

  toggleMenu(): void {
    if (this.disabled()) {
      return;
    }
    if (this.isOpen()) {
      this.closeMenu();
      return;
    }
    this.typedQuery.set('');
    this.measureAnchor();
    if (this.filteredOptions().length > 0) {
      this.isOpen.set(true);
    }
  }

  closeMenu(): void {
    this.isOpen.set(false);
    this.activeIndex.set(-1);
    this.typedQuery.set(null);
  }

  onInput(event: Event): void {
    const target = event.target;
    if (!(target instanceof HTMLInputElement)) {
      return;
    }
    this.typedQuery.set(target.value);
    this.activeIndex.set(-1);
    this.measureAnchor();
    this.isOpen.set(this.filteredOptions().length > 0);
  }

  onKeydown(event: KeyboardEvent): void {
    const items = this.filteredOptions();
    if (event.key === 'ArrowDown') {
      if (items.length === 0) {
        return;
      }
      event.preventDefault();
      if (!this.isOpen()) {
        this.measureAnchor();
        this.isOpen.set(true);
        this.activeIndex.set(0);
        return;
      }
      this.activeIndex.set((this.activeIndex() + 1) % items.length);
      return;
    }
    if (event.key === 'ArrowUp') {
      if (items.length === 0) {
        return;
      }
      event.preventDefault();
      if (!this.isOpen()) {
        this.measureAnchor();
        this.isOpen.set(true);
        this.activeIndex.set(items.length - 1);
        return;
      }
      const next = this.activeIndex() <= 0 ? items.length - 1 : this.activeIndex() - 1;
      this.activeIndex.set(next);
      return;
    }
    if (event.key === 'Enter' && this.isOpen() && this.activeIndex() >= 0) {
      const choice = items[this.activeIndex()];
      if (choice !== undefined) {
        event.preventDefault();
        this.choose(choice);
      }
      return;
    }
    if (event.key === 'Escape' && this.isOpen()) {
      event.preventDefault();
      event.stopPropagation();
      this.closeMenu();
      return;
    }
    if (event.key === 'Tab' && this.isOpen()) {
      this.closeMenu();
    }
  }

  choose(option: string): void {
    this.selected.emit(option);
    this.closeMenu();
  }

  onPopoverClosed(): void {
    if (this.isOpen()) {
      this.closeMenu();
    }
  }

  private measureAnchor(): void {
    const width = this.anchorRef()?.nativeElement.getBoundingClientRect().width ?? 0;
    if (width > 0) {
      this.panelWidth.set(Math.round(width));
    }
  }
}
