import { Injectable, inject } from '@angular/core';

import { LocalizationService } from './localization.service';

// Bound the number of time zone variants retained across shop changes.
const MAX_DATE_FORMATTERS = 32;
const MISSING = '—';
const DATE_ONLY = /^(\d{4})-(\d{2})-(\d{2})$/;
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/;

@Injectable({ providedIn: 'root' })
export class LocaleFormattingService {
  private readonly localization = inject(LocalizationService);

  private readonly currencies = new Map<string, Intl.NumberFormat>();
  private readonly dates = new Map<string, Intl.DateTimeFormat>();

  formatMoney(value: number | null | undefined): string {
    if (typeof value !== 'number' || !Number.isFinite(value)) return MISSING;
    const language = this.localization.currentLanguage();
    let formatter = this.currencies.get(language);
    if (!formatter) {
      formatter = new Intl.NumberFormat(language, {
        style: 'currency',
        currency: 'INR',
        minimumFractionDigits: 2,
        maximumFractionDigits: 2,
      });
      this.currencies.set(language, formatter);
    }
    return formatter.format(value);
  }

  formatBusinessDate(value: string | null | undefined): string {
    const date = this.parseBusinessDate(value);
    return date ? this.dateFormatter('UTC').format(date) : MISSING;
  }

  private parseBusinessDate(value: string | null | undefined): Date | null {
    const parts = typeof value === 'string' ? DATE_ONLY.exec(value) : null;
    if (!parts) return null;
    const year = Number(parts[1]);
    const month = Number(parts[2]);
    const day = Number(parts[3]);
    const date = new Date(0);
    date.setUTCFullYear(year, month - 1, day);
    date.setUTCHours(0, 0, 0, 0);
    if (
      date.getUTCFullYear() !== year ||
      date.getUTCMonth() !== month - 1 ||
      date.getUTCDate() !== day
    ) {
      return null;
    }
    return date;
  }

  private dateFormatter(timeZone: string, timeStyle?: 'short' | 'medium'): Intl.DateTimeFormat {
    const language = this.localization.currentLanguage();
    const key = `${language}:${timeStyle ?? 'date'}:${timeZone}`;
    let formatter = this.dates.get(key);
    if (!formatter) {
      formatter = new Intl.DateTimeFormat(language, { dateStyle: 'medium', timeStyle, timeZone });
      if (this.dates.size >= MAX_DATE_FORMATTERS) this.dates.clear();
      this.dates.set(key, formatter);
    }
    return formatter;
  }

  formatInstant(value: string | null | undefined, timeZone = 'Asia/Kolkata'): string {
    return this.formatDateTime(value, 'short', timeZone, false);
  }

  /**
   * Formats an exact deadline with seconds in the requested zone (default IST). Sub-second parts
   * are truncated by Intl, so the displayed instant is never later than the actual deadline.
   */
  formatExactInstant(value: string | null | undefined, timeZone = 'Asia/Kolkata'): string {
    return this.formatDateTime(value, 'medium', timeZone, timeZone === 'Asia/Kolkata');
  }

  private formatDateTime(
    value: string | null | undefined,
    timeStyle: 'short' | 'medium',
    timeZone: string,
    appendIst: boolean,
  ): string {
    if (
      !value ||
      typeof value !== 'string' ||
      !INSTANT.test(value) ||
      !this.parseBusinessDate(value.slice(0, 10))
    )
      return MISSING;
    const date = new Date(value);
    if (!Number.isFinite(date.getTime())) return MISSING;
    try {
      const formatted = this.dateFormatter(timeZone, timeStyle).format(date);
      return appendIst ? `${formatted} IST` : formatted;
    } catch (error) {
      if (error instanceof RangeError) return MISSING;
      throw error;
    }
  }
}
