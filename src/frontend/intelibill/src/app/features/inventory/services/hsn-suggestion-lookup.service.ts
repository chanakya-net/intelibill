import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import type { HsnSuggestion } from './inventory.models';
import { InventoryService } from './inventory.service';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import type { ShopDetails } from '../../shops/services/shop.service';

const MIN_PRODUCT_NAME_LENGTH = 3;

/**
 * Looks up HSN and GST rate for the product name of one form. Provide it on the form's component, so each
 * form remembers its own last name.
 */
@Injectable()
export class HsnSuggestionLookupService {
  private readonly inventoryService = inject(InventoryService);
  private readonly catalogue = inject(ShopGstCatalogueContextService);
  private readonly active = signal<{ name: string; profile: ShopDetails } | null>(null);
  private readonly suggestions = signal<readonly HsnSuggestion[] | null>([]);

  /** The pairs to choose between; empty unless the last lookup found more than one. */
  readonly choices = computed(() =>
    this.active()?.profile === this.catalogue.salesHsnLookupContext() ? this.suggestions() ?? [] : [],
  );
  readonly loading = computed(() => {
    const active = this.active();
    return active !== null && active.profile === this.catalogue.salesHsnLookupContext() && this.suggestions() === null;
  });

  /**
   * Resolves with the pair to fill in when the lookup found exactly one. With several it resolves with
   * null and publishes them as `choices`; with none, or when the lookup fails, it resolves with null.
   */
  async lookup(productName: string): Promise<HsnSuggestion | null> {
    const profile = this.catalogue.salesHsnLookupContext();
    const name = productName.trim();
    if (!profile || name.length < MIN_PRODUCT_NAME_LENGTH) {
      this.active.set(null);
      this.suggestions.set([]);
      return null;
    }

    const previous = this.active();
    if (previous?.name === name && previous.profile === profile) return null;

    const request = { name, profile };
    this.active.set(request);
    this.suggestions.set(null);
    try {
      const { suggestions } = await firstValueFrom(this.inventoryService.lookupHsn(name));
      if (this.active() !== request || this.catalogue.salesHsnLookupContext() !== profile) {
        return null;
      }
      this.suggestions.set(suggestions.length > 1 ? suggestions : []);
      return suggestions.length === 1 ? suggestions[0] : null;
    } catch {
      if (this.active() === request) this.active.set(null);
      return null;
    }
  }
}
