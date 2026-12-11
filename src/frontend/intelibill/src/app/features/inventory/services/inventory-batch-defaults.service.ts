import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import type { HsnLookupResult } from './inventory.models';
import { InventoryService } from './inventory.service';

@Injectable({ providedIn: 'root' })
export class InventoryBatchDefaultsService {
  private readonly inventoryService = inject(InventoryService);

  generateBatchNumber(date = new Date()): string {
    const localDate = formatLocalIsoDate(date).replace(/-/g, '');
    const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
    let suffix = '';
    for (let index = 0; index < 5; index += 1) {
      suffix += chars[Math.floor(Math.random() * chars.length)];
    }

    return `BN-${localDate}-${suffix}`;
  }

  lookupHsn(productName: string): Promise<HsnLookupResult> {
    return firstValueFrom(this.inventoryService.lookupHsn(productName));
  }

  parseTaxPercentage(taxPercentage: string): number {
    return Number.parseFloat(taxPercentage.replace('%', '').trim());
  }

  formatTaxPercentage(gstRate: number): string {
    return `${gstRate}%`;
  }

  /** The distinct HSN codes of a lookup, most likely first. */
  hsnCodeOptions(result: HsnLookupResult | null): string[] {
    return [...new Set((result?.suggestions ?? []).map((suggestion) => suggestion.hsnCode))];
  }

  /** The distinct GST rates of a lookup as "18%" text, most likely first. */
  taxRateOptions(result: HsnLookupResult | null): string[] {
    const rates = new Set((result?.suggestions ?? []).map((suggestion) => suggestion.gstRate));
    return [...rates].map((rate) => this.formatTaxPercentage(rate));
  }

  /** The GST rate to fill in without asking: the one rate every suggestion agrees on, if there is one. */
  getAutoTaxRatePercent(result: HsnLookupResult): number | null {
    const rates = new Set(result.suggestions.map((suggestion) => suggestion.gstRate));
    if (rates.size !== 1) {
      return null;
    }

    const [taxRatePercent] = rates;
    return Number.isFinite(taxRatePercent) ? taxRatePercent : null;
  }
}
