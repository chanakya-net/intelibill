import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

import type { SaleDto } from '../../services/sale.models';
import { SaleSummaryPanelComponent } from './sale-summary-panel.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const makeSale = (overrides: Partial<SaleDto> = {}): SaleDto => ({
  saleId: 'sale-1',
  invoiceNumber: 'INV-1',
  customerId: 'customer-1',
  customerName: 'Alice',
  customerPhone: '+919999111222',
  paymentMethod: 1,
  soldAt: '2026-05-05T10:00:00Z',
  paidAmount: 220,
  dueAmount: 0,
  totalBeforeDiscount: 220,
  totalDiscountAmount: 0,
  totalAmount: 220,
  totalTaxAmount: 20,
  creditNoteAppliedAmount: 0,
  creditNoteRedemptions: [],
  items: [],
  returns: [],
  warnings: [],
  document: null,
  isLegacyDocument: true,
  ...overrides,
});

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SaleSummaryPanelComponent', () => {
  it('shows subtotal, tax, total, payment and customer info', async () => {
    await setup();

    const fixture = TestBed.createComponent(SaleSummaryPanelComponent);
    fixture.componentInstance.sale = makeSale({
      totalDiscountAmount: 20,
      totalBeforeDiscount: 240,
    });
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Alice');
    expect(text).toContain('+919999111222');
    expect(text).toContain('Cash');
    expect(text).toContain('Before Discount');
    expect(text).toContain('₹240.00');
    expect(text).toContain('Tax Amount');
    expect(text).toContain('Grand Total');
    expect(text).toContain('Discount');
    expect(text).toContain('Total Savings');
  });

  it('shows credit note settlement separately from paid and due', async () => {
    await setup();

    const fixture = TestBed.createComponent(SaleSummaryPanelComponent);
    fixture.componentInstance.sale = makeSale({
      paidAmount: 180,
      dueAmount: 15,
      creditNoteAppliedAmount: 25,
      creditNoteRedemptions: [
        { creditNoteId: 'cn-1', code: 'CN-001', appliedAmount: 15 },
        { creditNoteId: 'cn-2', code: 'CN-002', appliedAmount: 10 },
      ],
    });
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Credit Note Settlement');
    expect(text).toContain('₹25.00');
    expect(text).toContain('Credit Note Codes');
    expect(text).toContain('CN-001');
    expect(text).toContain('CN-002');
    expect(text).not.toContain('discount');
    expect(text).not.toContain('cash payment');
  });

  it('renders paid, due, status, and credit-note settlement', async () => {
    await setup();

    const fixture = TestBed.createComponent(SaleSummaryPanelComponent);
    fixture.componentInstance.sale = makeSale({
      paidAmount: 180,
      dueAmount: 15,
      creditNoteAppliedAmount: 25,
      creditNoteRedemptions: [
        { creditNoteId: 'cn-1', code: 'CN-LONG-SETTLEMENT-001', appliedAmount: 25 },
      ],
    });
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Payment Mode');
    expect(text).toContain('Cash');
    expect(text).toContain('Paid Amount');
    expect(text).toContain('₹180.00');
    expect(text).toContain('Due Amount');
    expect(text).toContain('₹15.00');
    expect(text).toContain('Payment Status');
    expect(text).toContain('Partially Paid');
    expect(text).toContain('Credit Note Settlement');
    expect(text).toContain('CN-LONG-SETTLEMENT-001');
  });

  it('renders fully paid status when no amount remains due', async () => {
    await setup();

    const fixture = TestBed.createComponent(SaleSummaryPanelComponent);
    fixture.componentInstance.sale = makeSale({ paidAmount: 220, dueAmount: 0 });
    fixture.detectChanges();

    const statusPill = fixture.nativeElement.querySelectorAll('.sale-summary-pill')[1];
    expect(statusPill.textContent.trim()).toBe('Paid');
    expect(statusPill.textContent).not.toContain('Partially Paid');
  });

  it('renders unpaid status when no payment has been made', async () => {
    await setup();

    const fixture = TestBed.createComponent(SaleSummaryPanelComponent);
    fixture.componentInstance.sale = makeSale({ paidAmount: 0, dueAmount: 220 });
    fixture.detectChanges();

    const statusPill = fixture.nativeElement.querySelectorAll('.sale-summary-pill')[1];
    expect(statusPill.textContent.trim()).toBe('Unpaid');
    expect(statusPill.textContent).not.toContain('Partially Paid');
  });

  it('uses subtotalBeforeDiscount for discounted taxed sales instead of subtracting post-discount tax', async () => {
    await setup();

    const fixture = TestBed.createComponent(SaleSummaryPanelComponent);
    fixture.componentInstance.sale = makeSale({
      subtotalBeforeDiscount: 860,
      totalBeforeDiscount: 968,
      totalDiscountAmount: 50,
      totalTaxAmount: 99,
      totalAmount: 909,
      paidAmount: 909,
      dueAmount: 0,
    });
    fixture.detectChanges();

    expect(fixture.componentInstance.subtotalAmount()).toBe(860);
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('₹968.00');
    expect(text).toContain('₹909.00');

    fixture.componentRef.setInput(
      'sale',
      makeSale({
        subtotalBeforeDiscount: 860,
        totalBeforeDiscount: 968,
        totalDiscountAmount: 0,
        totalTaxAmount: 108,
        totalAmount: 968,
        paidAmount: 968,
        dueAmount: 0,
      }),
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('₹860.00');
  });

  it('shows the discount with its tax so before-discount less discount equals the total', async () => {
    await setup();

    const fixture = TestBed.createComponent(SaleSummaryPanelComponent);
    fixture.componentInstance.sale = makeSale({
      subtotalBeforeDiscount: 860,
      totalBeforeDiscount: 968,
      totalDiscountAmount: 50,
      totalTaxAmount: 99,
      totalAmount: 909,
      paidAmount: 909,
      dueAmount: 0,
    });
    fixture.detectChanges();

    const host: HTMLElement = fixture.nativeElement;
    const discountRow = host.querySelector('.sale-summary-row-discount');
    expect(discountRow?.textContent).toContain('Discount (incl. tax)');
    expect(discountRow?.textContent).toContain('-₹59.00');
    expect(host.querySelector('.sale-summary-savings')?.textContent).toContain('₹59.00');
    expect(host.textContent).not.toContain('₹50.00');
  });
});

async function setup(): Promise<void> {
  await TestBed.configureTestingModule({
    imports: [
      SaleSummaryPanelComponent,
      TranslocoTestingModule.forRoot({
        langs: { 'en-IN': enIN },
        translocoConfig: { defaultLang: 'en-IN', availableLangs: ['en-IN'] },
        preloadLangs: true,
      }),
    ],
  }).compileComponents();
}
