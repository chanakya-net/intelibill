import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Input,
  Output,
} from '@angular/core';
import { type FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { IbAutocompleteComponent, IbButtonDirective } from '@intelibill/ui';
import { LucideCamera } from '@lucide/angular';

export interface BarcodeFilterEvent {
  query: string;
  originalEvent?: Event;
}

let nextBarcodeFieldId = 0;

@Component({
  selector: 'app-inventory-barcode-field',
  standalone: true,
  imports: [ReactiveFormsModule, IbAutocompleteComponent, IbButtonDirective, LucideCamera, TranslocoPipe],
  templateUrl: './barcode-field.component.html',
  styleUrl: './barcode-field.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InventoryBarcodeFieldComponent {
  readonly inputId = `ib-barcode-field-${++nextBarcodeFieldId}`;

  @Input({ required: true }) control!: FormControl<string>;
  @Input() suggestions: string[] = [];
  @Input() loadingProduct = false;
  @Input() barcodeGenerating = false;
  @Input() barcodeGenerateError = '';
  @Input() productLookupError: string | null = null;
  @Input() barcodeReplaceConfirmVisible = false;
  @Input() showScanner = true;
  @Input() replaceConfirmKey = 'inventory.generateBarcodeReplaceConfirm';

  @Output() readonly filterRequested = new EventEmitter<BarcodeFilterEvent>();
  @Output() readonly selected = new EventEmitter<string>();
  @Output() readonly focusLost = new EventEmitter<void>();
  @Output() readonly scannerRequested = new EventEmitter<void>();
  @Output() readonly generateRequested = new EventEmitter<void>();
  @Output() readonly confirmReplace = new EventEmitter<void>();
  @Output() readonly cancelReplace = new EventEmitter<void>();

  onInput(event: Event): void {
    const query = (event.target as HTMLInputElement | null)?.value ?? '';
    this.filterRequested.emit({ query });
  }

  onFocus(): void {
    this.filterRequested.emit({ query: this.control.value ?? '' });
  }

  onBlur(): void {
    this.focusLost.emit();
  }

  onSelectSuggestion(suggestion: string): void {
    this.control.setValue(suggestion);
    this.selected.emit(suggestion);
  }
}
