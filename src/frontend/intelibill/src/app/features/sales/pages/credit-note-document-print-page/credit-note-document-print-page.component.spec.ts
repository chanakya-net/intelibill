import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { of, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { LocalizationService } from '../../../../core/i18n/localization.service';
import type { GstCreditNoteDocumentDto } from '../../services/sale.models';
import { SaleService } from '../../services/sale.service';
import { CreditNoteDocumentPrintPageComponent } from './credit-note-document-print-page.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const CREDIT_NOTE_DTO: GstCreditNoteDocumentDto = {
  saleReturnId: 'return-1',
  returnNumber: 'RET-20261105-0001',
  status: 'Issued',
  voidedAt: null,
  voidReason: null,
  document: {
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
      address: '12 Station Road, Pune',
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
  },
};

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('CreditNoteDocumentPrintPageComponent', () => {
  const saleService = {
    getSaleReturnCreditNote: vi.fn(),
  };
  let printSpy: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    saleService.getSaleReturnCreditNote.mockReset();
    saleService.getSaleReturnCreditNote.mockReturnValue(of(CREDIT_NOTE_DTO));
    printSpy = vi.spyOn(window, 'print').mockImplementation(() => undefined);
  });

  afterEach(() => {
    printSpy.mockRestore();
    TestBed.resetTestingModule();
  });

  async function setup(saleReturnId?: string) {
    await TestBed.configureTestingModule({
      imports: [
        CreditNoteDocumentPrintPageComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
          preloadLangs: true,
        }),
      ],
      providers: [
        { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
        { provide: SaleService, useValue: saleService },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap(saleReturnId ? { saleReturnId } : {}),
            },
          },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(CreditNoteDocumentPrintPageComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('loads and prints the frozen GST credit note document', async () => {
    const { el } = await setup('return-1');

    expect(saleService.getSaleReturnCreditNote).toHaveBeenCalledWith('return-1');
    expect(el.textContent).toContain('CN/2627/000012');
    expect(el.textContent).toContain('A/2627/000042');
    expect(printSpy).toHaveBeenCalledTimes(1);
  });

  it('shows a localized not-found error when the route parameter is missing', async () => {
    const { el } = await setup(undefined);

    expect(saleService.getSaleReturnCreditNote).not.toHaveBeenCalled();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'This return has no GST credit note.',
    );
    expect(printSpy).not.toHaveBeenCalled();
  });

  it('maps GstCreditNote.NotFound and displays support reference on API error', async () => {
    saleService.getSaleReturnCreditNote.mockReturnValue(
      throwError(() => ({
        error: { code: 'GstCreditNote.NotFound', traceId: 'trace-cn-1' },
      })),
    );

    const { el } = await setup('return-missing');

    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'This return has no GST credit note.',
    );
    expect(el.textContent).toContain('trace-cn-1');
    expect(printSpy).not.toHaveBeenCalled();
  });
});
