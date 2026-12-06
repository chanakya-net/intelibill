import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

import { LocalizationService } from '../../../core/i18n/localization.service';
import type { TaxComponent } from '../services/sale.models';
import { GstDocumentTaxSummaryComponent } from './gst-document-tax-summary.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

function rowText(row: HTMLElement): string {
  return Array.from(row.children)
    .map((cell) => (cell.textContent ?? '').replace(/\s+/g, ' ').trim())
    .join(' ');
}

describe('GstDocumentTaxSummaryComponent', () => {
  async function setup(components: readonly TaxComponent[]) {
    await TestBed.configureTestingModule({
      providers: [{ provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } }],
      imports: [
        GstDocumentTaxSummaryComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
          preloadLangs: true,
        }),
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(GstDocumentTaxSummaryComponent);
    fixture.componentRef.setInput('components', components);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('groups repeated tax components by kind and rate in statutory order', async () => {
    const { el } = await setup([
      { kind: 'Sgst', ratePercent: 9, taxableBase: 100, amount: 9 },
      { kind: 'Cgst', ratePercent: 9, taxableBase: 100, amount: 9 },
      { kind: 'Cgst', ratePercent: 9, taxableBase: 50, amount: 4.5 },
      { kind: 'Sgst', ratePercent: 9, taxableBase: 50, amount: 4.5 },
      { kind: 'Igst', ratePercent: 18, taxableBase: 200, amount: 36 },
    ]);

    const rows = Array.from(el.querySelectorAll('tbody tr') as NodeListOf<HTMLElement>).map(
      (row) => rowText(row),
    );
    expect(rows).toEqual([
      'CGST 9% ₹150.00 ₹13.50',
      'SGST 9% ₹150.00 ₹13.50',
      'IGST 18% ₹200.00 ₹36.00',
    ]);
  });

  it('renders nothing when there are no tax components', async () => {
    const { el } = await setup([]);

    expect(el.querySelector('.invoice__tax-summary')).toBeNull();
  });
});
