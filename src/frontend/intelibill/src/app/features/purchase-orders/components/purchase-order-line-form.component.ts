import { CommonModule, DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  EventEmitter,
  Output,
  inject,
  signal,
} from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideMinus, LucidePlus, LucideZap } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';

import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import { InputValidators } from '../../../shared/forms/input-validation';
import {
  nextComboboxIndex,
  scrollComboboxOptionIntoView,
} from '../../../shared/utils/combobox-navigation.util';
import { DefinitionAccessNoticeComponent } from '../../billing/status/definition-access-notice.component';
import { OperatingAccessHintService } from '../../billing/status/operating-access-hint.service';
import type { AddItemRequest } from '../../inventory/services/inventory.models';
import { InventoryService } from '../../inventory/services/inventory.service';
import type { CreatePurchaseOrderLineRequest } from '../services/purchase-order.service';

@Component({
  selector: 'app-purchase-order-line-form',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    ReactiveFormsModule,
    TranslocoPipe,
    IbButtonDirective,
    LucideMinus,
    LucidePlus,
    LucideZap,
    DefinitionAccessNoticeComponent,
  ],
  templateUrl: './purchase-order-line-form.component.html',
  styleUrl: './purchase-order-line-form.component.scss',
})
export class PurchaseOrderLineFormComponent {
  private readonly document = inject(DOCUMENT);
  private readonly fb = inject(FormBuilder);
  private readonly inventoryService = inject(InventoryService);
  private readonly catalogSync = inject(ProductCatalogSyncService);

  @Output() readonly lineSubmitted = new EventEmitter<CreatePurchaseOrderLineRequest>();
  readonly definitionAccess = inject(OperatingAccessHintService);
  readonly quickCreating = signal(false);
  readonly quickCreateError = signal('');
  readonly itemSuggestions = signal<string[]>([]);
  readonly itemSuggestionsOpen = signal(false);
  readonly activeSuggestionIndex = signal(-1);

  readonly form = this.fb.nonNullable.group({
    description: ['', InputValidators.requiredText(500)],
    expectedQuantity: [1, InputValidators.positiveInteger()],
    unitCost: [0, [Validators.required, Validators.min(0)]],
  });

  onItemSearch(event: { readonly query: string } | string): void {
    const query = typeof event === 'string' ? event : event.query;
    this.itemSuggestions.set(this.filterItemNames(query));
    this.activeSuggestionIndex.set(-1);
  }

  protected onDescriptionInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.onItemSearch(value);
    this.itemSuggestionsOpen.set(true);
  }

  protected onDescriptionFocus(): void {
    this.onItemSearch(this.form.controls.description.value);
    this.itemSuggestionsOpen.set(true);
  }

  protected onDescriptionBlur(): void {
    this.itemSuggestionsOpen.set(false);
    this.activeSuggestionIndex.set(-1);
  }

  protected itemOptionId(index: number): string {
    return `po-line-item-option-${index}`;
  }

  protected activeItemOptionId(): string | null {
    const index = this.activeSuggestionIndex();
    return this.itemSuggestionsOpen() && index >= 0 && index < this.itemSuggestions().length
      ? this.itemOptionId(index)
      : null;
  }

  protected onDescriptionKeydown(event: KeyboardEvent): void {
    const suggestions = this.itemSuggestions();
    const isOpen = this.itemSuggestionsOpen() && suggestions.length > 0;
    const next = nextComboboxIndex(event.key, this.activeSuggestionIndex(), suggestions.length, isOpen);
    if (next !== null) {
      event.preventDefault();
      if (!this.itemSuggestionsOpen()) {
        this.itemSuggestionsOpen.set(true);
      }
      this.activeSuggestionIndex.set(next);
      scrollComboboxOptionIntoView(this.itemOptionId(next), this.document);
      return;
    }
    if (event.key === 'Enter' && isOpen && this.activeSuggestionIndex() >= 0) {
      event.preventDefault();
      event.stopPropagation();
      this.selectSuggestion(suggestions[this.activeSuggestionIndex()]);
      return;
    }
    if (event.key === 'Escape' && isOpen) {
      event.preventDefault();
      event.stopPropagation();
      this.itemSuggestionsOpen.set(false);
      this.activeSuggestionIndex.set(-1);
    }
  }

  protected selectSuggestion(name: string): void {
    this.form.controls.description.setValue(name);
    this.itemSuggestionsOpen.set(false);
    this.activeSuggestionIndex.set(-1);
  }

  protected stepQuantity(delta: number): void {
    const current = Number(this.form.controls.expectedQuantity.value);
    const base = Number.isFinite(current) ? Math.floor(current) : 1;
    this.form.controls.expectedQuantity.setValue(Math.max(1, base + delta));
  }

  submitLine(): void {
    if (this.form.invalid) {
      return;
    }
    const line = this.buildLineFromSelectedItem();
    if (!line) {
      return;
    }
    this.lineSubmitted.emit(line);
    this.form.reset({ description: '', expectedQuantity: 1, unitCost: 0 });
  }

  async quickCreateProduct(): Promise<void> {
    if (
      this.form.controls.description.invalid ||
      this.quickCreating() ||
      this.definitionAccess.blockingMessage()
    ) {
      return;
    }

    this.quickCreateError.set('');
    const line = this.buildLineValues();
    if (!line.description) {
      this.quickCreateError.set('purchaseOrders.builder.quickCreateFailed');
      return;
    }

    const scope = this.definitionAccess.scope();
    this.quickCreating.set(true);
    try {
      const barcode = (
        await firstValueFrom(this.inventoryService.generateItemBarcode())
      ).barcode.trim();
      if (scope !== this.definitionAccess.scope() || this.definitionAccess.blockingMessage()) {
        return;
      }
      if (!barcode) {
        this.quickCreateError.set('purchaseOrders.builder.quickCreateFailed');
        return;
      }

      const payload: AddItemRequest = {
        name: line.description,
        barcode,
        description: null,
        uom: 'pcs',
        isActive: true,
        hsnCode: null,
        defaultTaxRatePercent: 0,
      };
      const item = await firstValueFrom(this.inventoryService.addItem(payload));
      if (scope !== this.definitionAccess.scope()) {
        return;
      }
      this.catalogSync.upsertEntry({ itemId: item.id, name: item.name, barcode: item.barcode });
      this.lineSubmitted.emit({
        itemId: item.id,
        description: item.name,
        expectedQuantity: line.expectedQuantity,
        unitCost: line.unitCost,
      });
      this.form.reset({ description: '', expectedQuantity: 1, unitCost: 0 });
    } catch (error) {
      this.quickCreateError.set(
        this.definitionAccess.creationError(error, scope, 'purchaseOrders.builder.quickCreateFailed') ?? '',
      );
    } finally {
      this.quickCreating.set(false);
    }
  }

  private buildLineFromSelectedItem(): CreatePurchaseOrderLineRequest | null {
    const value = this.buildLineValues();
    const entry = this.catalogSync.findByName(value.description);
    if (!entry) {
      return null;
    }
    return {
      itemId: entry.itemId,
      description: entry.name,
      expectedQuantity: value.expectedQuantity,
      unitCost: value.unitCost,
    };
  }

  private buildLineValues(): Omit<CreatePurchaseOrderLineRequest, 'itemId'> {
    const value = this.form.getRawValue();
    return {
      description: value.description.trim(),
      expectedQuantity: Number(value.expectedQuantity),
      unitCost: Number(value.unitCost),
    };
  }

  private filterItemNames(query: string): string[] {
    return this.catalogSync
      .filterByName(query)
      .map((entry) => entry.name)
      .slice(0, 20);
  }
}
