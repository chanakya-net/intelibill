import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, describe, expect, it, vi } from 'vitest';
import en from '../../../../../public/assets/i18n/en-IN.json';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { BlobDownloadService } from '../../../shared/utils/blob-download.service';
import { BillingAccountAuthority } from '../services/billing-account-authority.service';
import { PaymentConfirmationLinksComponent } from './payment-confirmation-links.component';
import { PaymentConfirmationService } from './payment-confirmation.service';
import { confirmations, type PaymentConfirmation } from './payment-confirmation.models';
import { requiredValue } from '../../../../../tests/helpers/required-value';

const account = '00000000-0000-4000-8000-000000000001';
const order = '00000000-0000-4000-8000-000000000002';
const id = '00000000-0000-4000-8000-000000000003';
const row = { confirmationId: id, reference: 'RCT-8M7P-K9V2', paymentReference: 'PAY-8M7P-K9V2',
  accountId: account, orderId: order, source: 'Online' as const,
  amountPaise: 12000, currency: 'INR' as const, verifiedAt: '2027-02-10T00:00:01Z',
    issuedAt: '2027-02-10T00:00:01Z', issuanceBasis: 'Verification' as const };
afterEach(() => TestBed.resetTestingModule());

function setup(document: () => Promise<Blob>,
  // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Keep the mock call signature and arity.
  list = async (_scope?: unknown, _order?: string, _after?: string): Promise<PaymentConfirmation[]> => [row]) {
  const scope = signal<{ userId: string; shopId: string } | null>({ userId: 'payer', shopId: 'shop' });
  const download = vi.fn();
  TestBed.configureTestingModule({
    imports: [TranslocoTestingModule.forRoot({ langs: { 'en-IN': en },
      translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' }, preloadLangs: true })],
    providers: [
      provideRouter([]),
      { provide: ShopContextService, useValue: { scope } },
      { provide: PaymentConfirmationService, useValue: { list, document } },
      { provide: BlobDownloadService, useValue: { download } },
    ],
  });
  const fixture = TestBed.createComponent(PaymentConfirmationLinksComponent);
  fixture.componentRef.setInput('account', account);
  fixture.componentRef.setInput('order', order);
  fixture.detectChanges();
  const click = (id: string) => fixture.nativeElement.querySelector(`[data-testid="${id}"]`).click();
  const settle = async () => {
    await fixture.whenStable();
    fixture.detectChanges();
  };
  return { fixture, click, settle, scope, download };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('immutable confirmation downloads', () => {
  it('downloads authenticated bytes under the receipt reference filename', async () => {
    const blob = new Blob(['PAYMENT CONFIRMATION'], { type: 'text/plain' });
    const page = setup(async () => blob);
    page.click('confirmation-list');
    await page.settle();
    page.click('confirmation-download');
    await page.settle();
    expect(page.download).toHaveBeenCalledExactlyOnceWith(blob, `payment-confirmation-${row.reference}.txt`);
  });

  it('traverses bounded pages without hiding earlier downloads', async () => {
    const rows = Array.from({ length: 51 }, (_, i) => ({ ...row,
      confirmationId: `00000000-0000-4000-8000-${String(i + 10).padStart(12, '0')}` }));
    const list = vi.fn(async (_scope?: unknown, _order?: string, after?: string) => {
      const start = after ? rows.findIndex(row => row.confirmationId === after) + 1 : 0;
      return rows.slice(start, start + 25);
    });
    const page = setup(async () => new Blob(['receipt']), list);
    page.click('confirmation-list');
    await page.settle();
    expect(page.fixture.nativeElement.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(25);
    page.click('confirmation-more');
    await page.settle();
    page.click('confirmation-more');
    await page.settle();
    expect(page.fixture.nativeElement.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(51);
    expect(list.mock.calls.map(call => call[2])).toEqual([undefined, rows[24].confirmationId, rows[49].confirmationId]);
    expect(page.fixture.nativeElement.querySelector('[data-testid="confirmation-more"]')).toBeNull();
    page.click('confirmation-download');
    await page.settle();
    expect(page.download).toHaveBeenCalledWith(expect.any(Blob), `payment-confirmation-${rows[0].reference}.txt`);
  });

  it('drops a download that completes after the owner scope changes', async () => {
    let complete!: (blob: Blob) => void;
    const page = setup(() => new Promise(resolve => {
      complete = resolve;
    }));
    page.click('confirmation-list');
    await page.settle();
    page.click('confirmation-download');
    page.scope.set({ userId: 'other', shopId: 'other-shop' });
    page.fixture.detectChanges();
    complete(new Blob(['private']));
    await page.settle();
    expect(page.download).not.toHaveBeenCalled();
    expect(page.fixture.nativeElement.querySelector('[data-testid="confirmation-download"]')).toBeNull();
  });

  it('drops a download after its component is destroyed', async () => {
    let complete!: (blob: Blob) => void;
    const page = setup(() => new Promise(resolve => {
      complete = resolve;
    }));
    page.click('confirmation-list');
    await page.settle();
    page.click('confirmation-download');
    page.fixture.destroy();
    complete(new Blob(['private']));
    await Promise.resolve();
    await Promise.resolve();
    expect(page.download).not.toHaveBeenCalled();
  });

  it('announces load outcomes and distinguishes receipts by their reference', async () => {
    const manual = {
      ...row,
      reference: 'RCT-7K3M-P9X2',
      paymentReference: 'MAN-7K3M-P9X2',
      confirmationId: '00000000-0000-4000-8000-000000000004',
      source: 'Manual' as const
    };
    const page = setup(async () => new Blob(['receipt']), async () => [row, manual]);
    const el = page.fixture.nativeElement as HTMLElement;
    page.click('confirmation-list');
    await page.settle();
    const status = requiredValue(el.querySelector('[data-testid="confirmation-status"]'));
    expect(status.getAttribute('role')).toBe('status');
    expect(status.textContent?.trim()).toBe('2 verified payment confirmations shown.');
    const names = Array.from(el.querySelectorAll('[data-testid="confirmation-download"]')).map(b => b.getAttribute('aria-label'));
    expect(names).toEqual([
      'Download payment confirmation RCT-8M7P-K9V2', 'Download payment confirmation RCT-7K3M-P9X2',
    ]);
    expect(el.textContent).toContain('PAY-8M7P-K9V2');
    expect(el.textContent).toContain('MAN-7K3M-P9X2');
    expect(el.textContent).toContain('₹120');
    expect(el.textContent).toContain('IST');
    expect(el.textContent).not.toContain(id);
    expect(el.textContent).toContain('Online payment');
    expect(el.textContent).toContain('Manual payment');

    page.click('confirmation-download');
    await page.settle();
    expect(status.textContent?.trim()).toBe(`Download of payment confirmation RCT-8M7P-K9V2 started.`);
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });

  it('keeps fully reserved receipts downloadable and leaves only the eligible refundable target', async () => {
    const second = { ...row, confirmationId: '00000000-0000-4000-8000-000000000004', reference: 'RCT-7K3M-P9X2',
      refundableAmountPaise: 4500 };
    const page = setup(async () => new Blob(['receipt']), async () => [{ ...row, refundableAmountPaise: 0 }, second]);
    page.click('confirmation-list');
    await page.settle();

    const root = page.fixture.nativeElement as HTMLElement;
    expect(root.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(2);
    const links = [...root.querySelectorAll('[data-testid="confirmation-request-refund"]')];
    expect(links).toHaveLength(1);
    expect(links[0].getAttribute('href')).toContain(second.confirmationId);
    expect(root.textContent).toContain('₹45.00');
  });

  it('says an empty list and a failed list or download apart, never announcing a failed download as started', async () => {
    const empty = setup(async () => new Blob(['x']), async () => []);
    empty.click('confirmation-list');
    await empty.settle();
    const emptyEl = empty.fixture.nativeElement as HTMLElement;
    expect(emptyEl.querySelector('[data-testid="confirmation-status"]')?.textContent?.trim())
      .toBe('No verified payment confirmation is available yet.');
    TestBed.resetTestingModule();

    const failing = setup(async () => {
      throw new Error('offline');
    }, async () => {
      throw new Error('offline');
    });
    const el = failing.fixture.nativeElement as HTMLElement;
    failing.click('confirmation-list');
    await failing.settle();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe('Could not load payment confirmations. Try again.');
    TestBed.resetTestingModule();

    const broken = setup(async () => {
      throw new Error('offline');
    });
    const brokenEl = broken.fixture.nativeElement as HTMLElement;
    broken.click('confirmation-list');
    await broken.settle();
    broken.click('confirmation-download');
    await broken.settle();
    expect(brokenEl.querySelector('[role="alert"]')?.textContent?.trim()).toBe('Could not download the confirmation. Try again.');
    expect(brokenEl.querySelector('[data-testid="confirmation-status"]')?.textContent).not.toContain('started');
    expect(broken.download).not.toHaveBeenCalled();
  });

  it('returns focus to the control that started the action once it finishes', async () => {
    const page = setup(async () => new Blob(['receipt']));
    const el = page.fixture.nativeElement as HTMLElement;
    document.body.appendChild(el);
    const list = requiredValue(
      el.querySelector<HTMLButtonElement>('[data-testid="confirmation-list"] button, button[data-testid="confirmation-list"]')
    );
    list.focus();
    list.click();
    await page.settle();
    await page.settle();
    expect(document.activeElement).toBe(list);
    el.remove();
  });

  it('moves focus to the last surviving receipt when More returns an empty final page, without stealing user-moved focus', async () => {
    const fullPage = Array.from({ length: 25 }, (_, i) => ({ ...row,
      confirmationId: `00000000-0000-4000-8000-${String(i + 10).padStart(12, '0')}` }));
    let finishSecond!: (rows: PaymentConfirmation[]) => void;
    const list = vi.fn((_scope?: unknown, _order?: string, after?: string) =>
      after ? new Promise<PaymentConfirmation[]>(resolve => {
        finishSecond = resolve;
      }) : Promise.resolve(fullPage));
    const page = setup(async () => new Blob(['receipt']), list);
    const el = page.fixture.nativeElement as HTMLElement;
    document.body.appendChild(el);
    try {
      page.click('confirmation-list');
      await page.settle();
      const more = requiredValue(el.querySelector<HTMLButtonElement>('[data-testid="confirmation-more"]'));
      more.focus();
      more.click();
      // Simulate disabled button losing focus to body as real browsers do.
      (document.activeElement as HTMLElement | null)?.blur?.();
      finishSecond([]);
      await page.settle();
      await page.settle();
      expect(el.querySelector('[data-testid="confirmation-more"]')).toBeNull();
      const downloads = el.querySelectorAll<HTMLElement>('[data-testid="confirmation-download"]');
      expect(downloads).toHaveLength(25);
      expect(document.activeElement).toBe(downloads[24]);
    } finally {
      el.remove();
    }

    TestBed.resetTestingModule();
    let finishSlow!: (rows: PaymentConfirmation[]) => void;
    const slowList = vi.fn((_scope?: unknown, _order?: string, after?: string) =>
      after ? new Promise<PaymentConfirmation[]>(resolve => {
        finishSlow = resolve;
      }) : Promise.resolve(fullPage));
    const held = setup(async () => new Blob(['receipt']), slowList);
    const heldEl = held.fixture.nativeElement as HTMLElement;
    document.body.appendChild(heldEl);
    try {
      held.click('confirmation-list');
      await held.settle();
      const more = requiredValue(heldEl.querySelector<HTMLButtonElement>('[data-testid="confirmation-more"]'));
      const firstRefund = requiredValue(heldEl.querySelector<HTMLAnchorElement>('[data-testid="confirmation-request-refund"]'));
      more.focus();
      more.click();
      firstRefund.focus();
      finishSlow([]);
      await held.settle();
      await held.settle();
      expect(document.activeElement).toBe(firstRefund);
    } finally {
      heldEl.remove();
    }
  });

  it('clears previously rendered commercial receipt rows on 403 membership denial for list refresh and document download', async () => {
    const denied = () => new HttpErrorResponse({ status: 403, error: { code: 'Billing.AccountAccessDenied' } });

    // Denial on list refresh.
    let denyList = false;
    const page = setup(async () => new Blob(['receipt']), async () => {
      if (denyList)
        throw denied();
      return [row];
    });
    const el = page.fixture.nativeElement as HTMLElement;
    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(1);
    expect(el.textContent).toContain('Online payment');
    expect(el.textContent).toContain(row.reference);

    denyList = true;
    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(0);
    expect(el.querySelectorAll('[data-testid="confirmation-request-refund"]')).toHaveLength(0);
    expect(el.querySelector('[data-testid="confirmation-more"]')).toBeNull();
    expect(el.textContent).not.toContain('Online payment');
    expect(el.textContent).not.toContain(row.reference);
    expect(el.querySelector('[data-testid="confirmation-status"]')?.textContent?.trim()).toBe('');
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.errors.denied);
    TestBed.resetTestingModule();

    // Denial on document download (with Blob error body as responseType: 'blob' emits).
    const blobDenied = new HttpErrorResponse({
      status: 403,
      error: new Blob([JSON.stringify({ code: 'Billing.AccountAccessDenied' })], { type: 'application/json' }),
    });
    const docPage = setup(async () => {
      throw blobDenied;
    }, async () => [row]);
    const docEl = docPage.fixture.nativeElement as HTMLElement;
    document.body.appendChild(docEl);
    try {
      docPage.click('confirmation-list');
      await docPage.settle();
      const dl = requiredValue(docEl.querySelector<HTMLButtonElement>('[data-testid="confirmation-download"]'));
      dl.focus();
      dl.click();
      await docPage.settle();
      await docPage.settle();
      expect(docEl.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(0);
      expect(docEl.querySelectorAll('[data-testid="confirmation-request-refund"]')).toHaveLength(0);
      expect(docEl.textContent).not.toContain('Online payment');
      expect(docEl.textContent).not.toContain(id);
      expect(docEl.querySelector('[data-testid="confirmation-status"]')?.textContent?.trim()).toBe('');
      expect(docEl.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.errors.denied);
      expect(document.activeElement).toBe(docEl.querySelector('[data-testid="confirmation-list"]'));
    } finally {
      docEl.remove();
    }
  });

  it('clears cached receipts and ignores late pre-denial reads or downloads when sibling account denial ' +
    'fires, while permitting fresh authorized reads and transient retries',
    async () => {
    let resolveList!: (rows: PaymentConfirmation[]) => void;
    let resolveDoc!: (blob: Blob) => void;
    let listCalls = 0;
    const list = vi.fn(() => {
      listCalls++;
      if (listCalls === 1)
        return Promise.resolve([row]);
      if (listCalls === 2)
        return new Promise<PaymentConfirmation[]>(resolve => {
        resolveList = resolve;
      });
      if (listCalls === 3)
        return Promise.reject(new HttpErrorResponse({ status: 503 }));
      return Promise.resolve([row]);
    });
    const doc = vi.fn(() => new Promise<Blob>(resolve => {
      resolveDoc = resolve;
    }));
    const page = setup(doc, list);
    const authority = TestBed.inject(BillingAccountAuthority);
    const el = page.fixture.nativeElement as HTMLElement;

    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(1);

    // Start a pre-denial refresh and fire an account-wide denial from the sibling panel while route/shop stay unchanged.
    page.click('confirmation-list');
    authority.deny('payer', account, new HttpErrorResponse({ status: 403, error: { code: 'Billing.AccountAccessDenied' } }));
    page.fixture.detectChanges();
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(0);
    expect(el.querySelectorAll('[data-testid="confirmation-request-refund"]')).toHaveLength(0);
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.errors.denied);

    // Late pre-denial list completion must not repopulate rows.
    resolveList([row]);
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(0);
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.errors.denied);

    // Transient 503 on next read surfaces listError, then fresh authorized read succeeds and confirms authority.
    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.confirmation.listError);
    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(1);
    expect(authority.state('payer', account).denied).toBe(false);

    // Pending pre-denial download must also be dropped after a new account denial.
    page.click('confirmation-download');
    authority.deny('payer', account, new HttpErrorResponse({ status: 403, error: { code: 'Billing.AccountAccessDenied' } }));
    page.fixture.detectChanges();
    resolveDoc(new Blob(['stale-private']));
    await page.settle();
    expect(page.download).not.toHaveBeenCalled();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(0);
    expect(el.querySelector('[data-testid="confirmation-status"]')?.textContent?.trim()).toBe('');
  });

  it('clears only the obsolete account-denied alert on sibling recovery without refetching or restoring rows', async () => {
    const list = vi.fn(async () => [row]);
    const page = setup(async () => new Blob(['receipt']), list);
    const authority = TestBed.inject(BillingAccountAuthority);
    const el = page.fixture.nativeElement as HTMLElement;

    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(1);

    authority.deny('payer', account, new HttpErrorResponse({ status: 403, error: { code: 'Billing.AccountAccessDenied' } }));
    page.fixture.detectChanges();
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(0);
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.errors.denied);

    authority.confirm('payer', account);
    page.fixture.detectChanges();
    await page.settle();
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(0);
    expect(el.querySelector('[data-testid="confirmation-status"]')?.textContent?.trim()).toBe('');
    expect(list).toHaveBeenCalledTimes(1);
  });

  it('preserves independent 503/401 errors and in-flight post-denial reads across sibling recovery', async () => {
    let resolveInFlight!: (rows: PaymentConfirmation[]) => void;
    let calls = 0;
    const list = vi.fn(() => {
      calls++;
      if (calls === 1)
        return Promise.reject(new HttpErrorResponse({ status: 503 }));
      if (calls === 2)
        return Promise.reject(new HttpErrorResponse({ status: 401 }));
      return new Promise<PaymentConfirmation[]>(resolve => {
        resolveInFlight = resolve;
      });
    });
    const page = setup(async () => new Blob(['receipt']), list);
    const authority = TestBed.inject(BillingAccountAuthority);
    const el = page.fixture.nativeElement as HTMLElement;
    const deny = () => authority.deny(
      'payer', account, new HttpErrorResponse({ status: 403, error: { code: 'Billing.AccountAccessDenied' } }),
    );

    deny();
    page.fixture.detectChanges();
    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.confirmation.listError);
    authority.confirm('payer', account);
    page.fixture.detectChanges();
    await page.settle();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.confirmation.listError);

    deny();
    page.fixture.detectChanges();
    page.click('confirmation-list');
    await page.settle();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.errors.denied);
    authority.confirm('payer', account);
    page.fixture.detectChanges();
    await page.settle();
    expect(el.querySelector('[role="alert"]')?.textContent?.trim()).toBe(en.billing.checkout.payment.errors.denied);

    deny();
    page.fixture.detectChanges();
    page.click('confirmation-list');
    authority.confirm('payer', account);
    page.fixture.detectChanges();
    resolveInFlight([row]);
    await page.settle();
    expect(el.querySelectorAll('[data-testid="confirmation-download"]')).toHaveLength(1);
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(list).toHaveBeenCalledTimes(3);
  });

  it('rejects cross-account, malformed and non-full-amount list records', () => {
    expect(confirmations([row], account, order)).toEqual([row]);
    expect(() => confirmations(Array.from({ length: 26 }, (_, i) => ({ ...row,
      confirmationId: `00000000-0000-4000-8000-${String(i + 10).padStart(12, '0')}` })), account, order)).toThrow();
    for (const patch of [{ accountId: id }, { orderId: id }, { amountPaise: 0 }, { amountPaise: 1.2 },
      { issuanceBasis: 'Invented' }, { verifiedAt: 'bad' }, { confirmationId: '../file' }])
      expect(() => confirmations([{ ...row, ...patch }], account, order)).toThrow();
  });
});
