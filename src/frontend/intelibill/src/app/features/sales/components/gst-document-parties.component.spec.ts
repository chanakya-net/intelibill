import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

import { LocalizationService } from '../../../core/i18n/localization.service';
import type { InvoiceDocumentBuyer, InvoiceDocumentSeller } from '../services/sale.models';
import { GstDocumentPartiesComponent } from './gst-document-parties.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const SELLER: InvoiceDocumentSeller = {
  legalName: 'Acme Traders Private Limited',
  tradeName: 'Acme Mart',
  address: '12 Station Road, Pune, Maharashtra, 411001',
  stateCode: '27',
  stateName: 'Maharashtra',
  gstin: '27AAPFU0939F1ZV',
  taxRegime: 'Regular',
};

const BUYER: InvoiceDocumentBuyer = {
  name: 'Bharat Stores',
  phone: '+919811111111',
  address: '5 Market Lane, Bengaluru',
  gstin: '29AAGCB7383J1Z4',
  stateCode: '29',
  stateName: 'Karnataka',
};

describe('GstDocumentPartiesComponent', () => {
  async function setup(overrides: {
    seller?: Partial<InvoiceDocumentSeller>;
    buyer?: Partial<InvoiceDocumentBuyer>;
    documentNumber?: string | null;
    reverseCharge?: boolean;
  } = {}) {
    await TestBed.configureTestingModule({
      providers: [{ provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } }],
      imports: [
        GstDocumentPartiesComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
          preloadLangs: true,
        }),
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(GstDocumentPartiesComponent);
    fixture.componentRef.setInput('seller', { ...SELLER, ...overrides.seller });
    fixture.componentRef.setInput('buyer', { ...BUYER, ...overrides.buyer });
    fixture.componentRef.setInput('titleKey', 'sales.gstCreditNote.title');
    fixture.componentRef.setInput('numberLabelKey', 'sales.gstCreditNote.number');
    fixture.componentRef.setInput(
      'documentNumber',
      overrides.documentNumber === undefined ? 'CN/2627/000001' : overrides.documentNumber,
    );
    fixture.componentRef.setInput('dateLabelKey', 'sales.gstCreditNote.date');
    fixture.componentRef.setInput('businessDate', '2026-11-05');
    fixture.componentRef.setInput('placeOfSupplyStateCode', '29');
    fixture.componentRef.setInput('placeOfSupplyStateName', 'Karnataka');
    fixture.componentRef.setInput('reverseCharge', overrides.reverseCharge ?? false);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('renders seller, document meta and buyer details from snapshot inputs', async () => {
    const { el } = await setup();

    expect(el.querySelector('.invoice__shop-name')?.textContent).toContain(
      'Acme Traders Private Limited',
    );
    expect(el.querySelector('.invoice__shop-trade-name')?.textContent).toContain('Acme Mart');
    expect(el.querySelector('.invoice__header')?.textContent).toContain('GSTIN: 27AAPFU0939F1ZV');
    expect(el.querySelector('.invoice__document-title')?.textContent?.trim()).toBe(
      'GST Credit Note',
    );
    expect(el.querySelector('.invoice__meta')?.textContent).toContain('CN/2627/000001');
    expect(el.querySelector('.invoice__meta')?.textContent).toContain('Karnataka (29)');
    expect(el.querySelector('.invoice__meta')?.textContent).toContain('Reverse Charge: No');
    expect(el.querySelector('.invoice__customer')?.textContent).toContain('Bharat Stores');
    expect(el.querySelector('.invoice__customer')?.textContent).toContain(
      'GSTIN: 29AAGCB7383J1Z4',
    );
  });

  it('omits trade name when identical to legal name and shows walk-in fallback when buyer is anonymous', async () => {
    const { el } = await setup({
      seller: { tradeName: 'Acme Traders Private Limited', gstin: null },
      buyer: { name: null, phone: null, address: null, gstin: null, stateCode: null, stateName: null },
      documentNumber: null,
      reverseCharge: true,
    });

    expect(el.querySelector('.invoice__shop-trade-name')).toBeNull();
    expect(el.querySelector('.invoice__header')?.textContent).not.toContain('GSTIN');
    expect(el.querySelector('.invoice__meta')?.textContent).not.toContain('Credit Note Number');
    expect(el.querySelector('.invoice__meta')?.textContent).toContain('Reverse Charge: Yes');
    expect(el.querySelector('.invoice__customer')?.textContent).toContain('Walk-in');
  });
});
