import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  OnChanges,
  Output,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbButtonDirective, IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideCamera, LucidePackage, LucideSearch } from '@lucide/angular';
import { AutoComplete, AutoCompleteCompleteEvent, AutoCompleteModule } from 'primeng/autocomplete';

let batchSearchSequence = 0;

@Component({
  selector: 'app-batch-search-bar',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    AutoCompleteModule,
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
  readonly searchInputId = `batch-search-${++batchSearchSequence}`;
  @Input() pickerOpen = false;
  @Input() searchTerm = '';
  @Input() loading = false;
  @Input() searchSuggestions: string[] = [];

  @Output() search = new EventEmitter<string>();
  @Output() openPicker = new EventEmitter<void>();
  @Output() searchTermChanged = new EventEmitter<string>();
  @Output() suggestionFilter = new EventEmitter<string>();
  @Output() suggestionSelected = new EventEmitter<string>();
  @Output() cameraOpen = new EventEmitter<void>();

  private readonly autocomplete = viewChild(AutoComplete);
  private suggestionSelectionEvent: Event | undefined;

  ngOnChanges(): void {
    if (this.pickerOpen) {
      this.closeSuggestions();
    }
  }

  private cancelPendingSuggestions(): AutoComplete | undefined {
    const autocomplete = this.autocomplete();
    if (autocomplete) {
      clearTimeout(autocomplete.searchTimeout);
      autocomplete.searchTimeout = undefined;
      autocomplete.loading = false;
    }
    return autocomplete;
  }

  private closeSuggestions(): void {
    const autocomplete = this.cancelPendingSuggestions();
    autocomplete?.hide();
    autocomplete?.inputEL?.nativeElement.blur();
  }

  emitSearch(value = this.searchTerm): void {
    this.closeSuggestions();
    this.search.emit(value);
  }

  onSearchTermChanged(value: string | null): void {
    this.searchTermChanged.emit((value ?? '').toString());
  }

  onComplete(event: AutoCompleteCompleteEvent): void {
    if (this.pickerOpen) {
      this.cancelPendingSuggestions();
      return;
    }
    this.suggestionFilter.emit(event.query);
  }

  onSuggestionSelected(value: string, event?: Event): void {
    this.suggestionSelectionEvent = event;
    this.suggestionSelected.emit(value);
  }

  onEnterKey(event: Event): void {
    // AutoComplete processes selection on the inner input first. Only an actual
    // selection consumes the search intent (an open list also prevents default).
    const selectedSuggestion = this.suggestionSelectionEvent === event;
    this.suggestionSelectionEvent = undefined;
    event.preventDefault();
    event.stopPropagation();
    if (!selectedSuggestion && !(event instanceof KeyboardEvent && event.isComposing)) {
      // Enter can arrive before the parent's @Input reflects a fast scanner/edit.
      this.emitSearch(
        event.target instanceof HTMLInputElement ? event.target.value : this.searchTerm,
      );
    }
  }

  onOpenPicker(): void {
    this.closeSuggestions();
    this.openPicker.emit();
  }

  openScanner(): void {
    this.cameraOpen.emit();
  }
}
