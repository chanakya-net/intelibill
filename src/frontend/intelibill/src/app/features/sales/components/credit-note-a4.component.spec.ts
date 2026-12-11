import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

import { LocalizationService } from '../../../core/i18n/localization.service';
import type { GstCreditNoteDocument, GstCreditNoteStatus } from '../services/sale.models';
import { CreditNoteA4Component } from './credit-note-a4.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

function makeCreditNoteDocument(
  overrides: Partial<GstCreditNoteDocument> = {},
): GstCreditNoteDocument {
  return {
    version: 1,
    nature: 'CreditNote',
    issuedAt: '2026-11-05T08:00:00Z',
    businessDate: '2026-11-05',
    fiscalYearStart: 2026,
    seriesCode: 'CN',
    number: 'CN/2627/000012',
    seller: {
      legalName: 'Acme Traders Private Limited',
      tradeName: 'Acme Mart',
      address: '12 Station Road, Pune, Maharashtra, 411001',
      stateCode: '27',
      stateName: 'Maharashtra',
      gstin: '27AAPFU0939F1ZV',
      taxRegime: 'Regular',
    },
    buyer: {
      name: 'Bharat Stores',
      phone: '+919811111111',
      address: '5 Market Lane, Pune',
      gstin: '27AAGCB7383J1Z8',
      stateCode: '27',
      stateName: 'Maharashtra',
    },
    placeOfSupplyStateCode: '27',
    placeOfSupplyStateName: 'Maharashtra',
    isInterstate: false,
    reverseCharge: false,
    original: {
      number: 'A/2627/000042',
      businessDate: '2026-11-03',
      documentType: 'TaxInvoice',
      fiscalYearStart: 2026,
      invoiceTotal: 236,
    },
    reason: 'SalesReturn',
    lines: [
      {
        lineNumber: 1,
        originalLineNumber: 1,
        saleItemId: 'sale-item-1',
        description: 'Basmati Rice 5kg',
        hsnOrSac: '10063020',
        uom: 'NOS',
        quantity: 1,
        taxableValue: 100,
        taxRatePercent: 18,
        supplyClass: 'Taxable',
        taxComponents: [
          { kind: 'Cgst', ratePercent: 9, taxableBase: 100, amount: 9 },
          { kind: 'Sgst', ratePercent: 9, taxableBase: 100, amount: 9 },
        ],
        lineTotal: 118,
      },
    ],
    totals: {
      taxableValue: 100,
      exemptValue: 0,
      components: [
        { kind: 'Cgst', ratePercent: 9, taxableBase: 100, amount: 9 },
        { kind: 'Sgst', ratePercent: 9, taxableBase: 100, amount: 9 },
      ],
      totalTax: 18,
      noteValue: 118,
    },
    taxCalculation: 'component-split/1',
    ...overrides,
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('CreditNoteA4Component', () => {
  async function setup(options: {
    document?: GstCreditNoteDocument;
    status?: GstCreditNoteStatus;
    voidReason?: string | null;
  } = {}) {
    await TestBed.configureTestingModule({
      providers: [{ provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } }],
      imports: [
        CreditNoteA4Component,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
          preloadLangs: true,
        }),
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(CreditNoteA4Component);
    fixture.componentRef.setInput('document', options.document ?? makeCreditNoteDocument());
    fixture.componentRef.setInput('status', options.status ?? 'Issued');
    fixture.componentRef.setInput('voidReason', options.voidReason ?? null);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('renders credit note number, original invoice reference, lines, tax summary and totals', async () => {
    const { el } = await setup();
    const text = el.textContent ?? '';

    expect(text).toContain('GST Credit Note');
    expect(text).toContain('CN/2627/000012');
    expect(text).toContain('A/2627/000042');
    expect(text).toContain('3 Nov 2026');
    expect(text).toContain('5 Nov 2026');
    expect(text).toContain('Sales return');
    expect(text).toContain('Issued');
    expect(text).toContain('Basmati Rice 5kg');
    expect(text).toContain('10063020');
    expect(text).toContain('CGST');
    expect(text).toContain('SGST');
    expect(text).toContain('₹100.00');
    expect(text).toContain('₹18.00');
    expect(text).toContain('₹118.00');
    expect(text).toContain('For Acme Traders Private Limited');
    expect(el.querySelector('.credit-note__cancelled-mark')).toBeNull();
  });

  it('renders the translated cancelled watermark and reason when status is Cancelled', async () => {
    const { el } = await setup({
      status: 'Cancelled',
      voidReason: 'Voided return entry',
    });

    const mark = el.querySelector('.credit-note__cancelled-mark');
    expect(mark).not.toBeNull();
    expect(mark?.textContent).toContain('Cancelled');
    expect(mark?.textContent).toContain('Voided return entry');
  });

  it('renders exempt value row when the note includes exempt lines without tax components', async () => {
    const { el } = await setup({
      document: makeCreditNoteDocument({
        lines: [
          {
            lineNumber: 1,
            originalLineNumber: 1,
            saleItemId: 'sale-item-1',
            description: 'Fresh Vegetables',
            hsnOrSac: '0709',
            uom: 'KGS',
            quantity: 2,
            taxableValue: 200,
            taxRatePercent: 0,
            supplyClass: 'Exempt',
            taxComponents: [],
            lineTotal: 200,
          },
        ],
        totals: {
          taxableValue: 0,
          exemptValue: 200,
          components: [],
          totalTax: 0,
          noteValue: 200,
        },
      }),
    });

    expect(el.querySelector('.invoice__tax-summary')).toBeNull();
    expect(el.querySelector('.invoice__totals')?.textContent).toContain('Exempt Value');
    expect(el.querySelector('.invoice__totals')?.textContent).toContain('₹200.00');
  });
});
