import { CommonModule } from '@angular/common';
import {
  type ElementRef,
  type OnChanges,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  EventEmitter,
  Input,
  Output,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCamera, LucidePackage, LucideSearch } from '@lucide/angular';

import { nextComboboxIndex, scrollComboboxOptionIntoView } from '../../../../shared/utils/combobox-navigation.util';

export interface SearchQueryEvent {
  readonly query: string;
}

let batchSearchSequence = 0;

@Component({
  selector: 'app-batch-search-bar',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    IbButtonDirective,
    IbKbdComponent,
    LucideCamera,
    LucidePackage,
    LucideSearch,
    TranslocoPipe,
  ],
  templateUrl: './batch-search-bar.component.html',
  styleUrl: './batch-search-bar.component.scss',
})
export class BatchSearchBarComponent implements OnChanges {
  private readonly destroyRef = inject(DestroyRef);

  readonly searchInputId = `batch-search-${++batchSearchSequence}`;
  readonly listboxId = `${this.searchInputId}-listbox`;
  readonly debounceMs = 200;

  @Input() pickerOpen = false;
  @Input() searchTerm = '';
  @Input() loading = false;
  @Input() searchSuggestions: string[] = [];

  // eslint-disable-next-line @angular-eslint/no-output-native -- Existing parent templates bind to the search output.
  @Output() readonly search = new EventEmitter<string>();
  @Output() readonly openPicker = new EventEmitter<void>();
  @Output() readonly searchTermChanged = new EventEmitter<string>();
  @Output() readonly suggestionFilter = new EventEmitter<string>();
  @Output() readonly suggestionSelected = new EventEmitter<string>();
  @Output() readonly cameraOpen = new EventEmitter<void>();

  readonly suggestionsOpen = signal(false);
  readonly hasSearched = signal(false);
  readonly activeIndex = signal(-1);

  private readonly inputElement = viewChild<ElementRef<HTMLInputElement>>('searchInput');
  private searchTimeout: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    this.destroyRef.onDestroy(() => this.cancelPendingSuggestions());
  }

  get visibleSuggestions(): readonly string[] {
    return this.pickerOpen ? [] : this.searchSuggestions;
  }

  get isPanelVisible(): boolean {
    if (!this.suggestionsOpen() || this.pickerOpen) {
      return false;
    }
    return this.visibleSuggestions.length > 0 || this.hasSearched();
  }

  get hasPendingDebounce(): boolean {
    return this.searchTimeout !== undefined;
  }

  optionId(index: number): string {
    return `${this.listboxId}-option-${index}`;
  }

  activeOptionId(): string | null {
    const index = this.activeIndex();
    return this.isPanelVisible && index >= 0 && index < this.visibleSuggestions.length
      ? this.optionId(index)
      : null;
  }

  ngOnChanges(): void {
    if (this.pickerOpen) {
      this.closeSuggestions(true);
    }
  }

  openSuggestions(): void {
    if (this.pickerOpen) {
      return;
    }
    this.suggestionsOpen.set(true);
    this.activeIndex.set(-1);
  }

  private cancelPendingSuggestions(): void {
    if (this.searchTimeout !== undefined) {
      clearTimeout(this.searchTimeout);
      this.searchTimeout = undefined;
    }
  }

  private closeSuggestions(blurInput = false): void {
    this.cancelPendingSuggestions();
    this.suggestionsOpen.set(false);
    this.hasSearched.set(false);
    this.activeIndex.set(-1);
    if (blurInput) {
      this.inputElement()?.nativeElement.blur();
    }
  }

  emitSearch(value = this.searchTerm): void {
    this.closeSuggestions(true);
    this.search.emit(value);
  }

  onSearchTermChanged(value: string | null): void {
    const nextValue = (value ?? '').toString();
    this.searchTermChanged.emit(nextValue);
    this.cancelPendingSuggestions();

    if (this.pickerOpen || !nextValue.trim()) {
      this.suggestionsOpen.set(false);
      this.hasSearched.set(false);
      this.activeIndex.set(-1);
      return;
    }

    this.searchTimeout = setTimeout(() => {
      this.searchTimeout = undefined;
      if (this.pickerOpen) {
        return;
      }
      this.hasSearched.set(true);
      this.suggestionsOpen.set(true);
      this.activeIndex.set(-1);
      this.onComplete({ query: nextValue });
    }, this.debounceMs);
  }

  onComplete(event: SearchQueryEvent): void {
    if (this.pickerOpen) {
      this.closeSuggestions(false);
      return;
    }
    this.suggestionFilter.emit(event.query);
  }

  onSuggestionSelected(value: string): void {
    this.closeSuggestions(false);
    this.suggestionSelected.emit(value);
  }

  onInputBlur(): void {
    this.suggestionsOpen.set(false);
    this.activeIndex.set(-1);
  }

  onInputKeydown(event: KeyboardEvent): void {
    const next = nextComboboxIndex(
      event.key,
      this.activeIndex(),
      this.visibleSuggestions.length,
      this.suggestionsOpen(),
    );
    if (next !== null) {
      event.preventDefault();
      if (!this.suggestionsOpen()) {
        this.suggestionsOpen.set(true);
      }
      this.activeIndex.set(next);
      scrollComboboxOptionIntoView(
        this.optionId(next),
        (event.currentTarget as Element | null)?.ownerDocument,
      );
      return;
    }

    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      return;
    }

    if (event.key === 'Escape') {
      if (this.suggestionsOpen() || this.hasPendingDebounce) {
        event.preventDefault();
        event.stopPropagation();
        this.closeSuggestions(false);
      }
      return;
    }

    if (event.key === 'Enter') {
      this.onEnterKey(event);
    }
  }

  onEnterKey(event: Event): void {
    event.preventDefault();
    event.stopPropagation();
    if (event instanceof KeyboardEvent && event.isComposing) {
      return;
    }

    const index = this.activeIndex();
    if (this.suggestionsOpen() && index >= 0 && index < this.visibleSuggestions.length) {
      this.onSuggestionSelected(this.visibleSuggestions[index]);
      return;
    }

    this.emitSearch(
      event.target instanceof HTMLInputElement ? event.target.value : this.searchTerm,
    );
  }

  onOpenPicker(): void {
    this.closeSuggestions(true);
    this.openPicker.emit();
  }

  openScanner(): void {
    this.cameraOpen.emit();
  }
}
