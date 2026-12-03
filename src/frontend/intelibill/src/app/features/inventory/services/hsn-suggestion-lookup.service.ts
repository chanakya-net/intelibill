import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import type { HsnSuggestion } from './inventory.models';
import { InventoryService } from './inventory.service';

const MIN_PRODUCT_NAME_LENGTH = 3;

/**
 * Looks up HSN and GST rate for the product name of one form. Provide it on the form's component, so each
 * form remembers its own last name.
 */
@Injectable()
export class HsnSuggestionLookupService {
  private readonly inventoryService = inject(InventoryService);
  private readonly inFlight = signal(0);
  private lastName: string | null = null;

  /** The pairs to choose between; empty unless the last lookup found more than one. */
  readonly choices = signal<readonly HsnSuggestion[]>([]);
  readonly loading = computed(() => this.inFlight() > 0);

  /**
   * Resolves with the pair to fill in when the lookup found exactly one. With several it resolves with
   * null and publishes them as `choices`; with none, or when the lookup fails, it resolves with null.
   */
  async lookup(productName: string): Promise<HsnSuggestion | null> {
    const name = productName.trim();
    if (name.length < MIN_PRODUCT_NAME_LENGTH) {
      this.lastName = null;
      this.choices.set([]);
      return null;
    }
    // The name field loses focus when the popup opens and again on every later tab through the form.
    // Asking again for the same name would reopen the popup each time.
    if (name === this.lastName) {
      return null;
    }

    this.lastName = name;
    this.choices.set([]);
    this.inFlight.update((count) => count + 1);
    try {
      const { suggestions } = await firstValueFrom(this.inventoryService.lookupHsn(name));
      if (this.lastName !== name) {
        return null;
      }
      this.choices.set(suggestions.length > 1 ? suggestions : []);
      return suggestions.length === 1 ? suggestions[0] : null;
    } catch {
      if (this.lastName === name) {
        this.lastName = null;
        this.choices.set([]);
      }
      return null;
    } finally {
      this.inFlight.update((count) => count - 1);
    }
  }
}
