import type { Route, Locator } from '@playwright/test';
import { expect, type Page } from '@playwright/test';
import { mockExternalRequests, waitForStablePage } from '../support/audit-page';

export interface MockExpense {
  readonly id: string;
  readonly amount: number;
  readonly categoryName: string;
  readonly paidTo: string;
  readonly expenseDate: string;
  readonly isVoided: boolean;
  readonly description?: string | null;
  readonly createdAt?: string;
}

export const EXPENSES: readonly MockExpense[] = [
  {
    id: 'expense-rent',
    amount: 25000,
    categoryName: 'Office Rent',
    paidTo: 'Bengaluru Property Holdings',
    expenseDate: '2026-07-20',
    isVoided: false,
  },
  {
    id: 'expense-utilities',
    amount: 1875.5,
    categoryName: 'Utilities',
    paidTo: 'BESCOM',
    expenseDate: '2026-07-18',
    isVoided: true,
  },
  {
    id: 'expense-supplies',
    amount: 760.25,
    categoryName: 'Office Supplies',
    paidTo: 'Long Name Stationery and Office Supplies Cooperative',
    expenseDate: '2026-07-15',
    isVoided: false,
  },
];

export const DETAIL = {
  ...EXPENSES[0],
  shopId: 'ui-audit-shop',
  categoryId: 'category-rent',
  description: 'Monthly office rent',
  actorUserId: 'ui-audit-owner',
  originalExpenseId: null,
  createdAt: '2026-07-20T09:30:00Z',
};

export const LOCALE_EXPECTATIONS = {
  'bn-IN': 'এই খরচটি রেকর্ড বা সংশোধন করা যায়নি। অনুগ্রহ করে আবার চেষ্টা করুন।',
  'en-IN': 'Unable to record or correct this expense. Please try again.',
  'gu-IN': 'આ ખર્ચ નોંધવામાં અથવા સુધારવામાં અસમર્થ. કૃપા કરીને ફરી પ્રયાસ કરો.',
  'hi-IN': 'इस खर्च को दर्ज या सुधारने में असमर्थ। कृपया पुनः प्रयास करें।',
  'kn-IN': 'ಈ ವೆಚ್ಚವನ್ನು ದಾಖಲಿಸಲು ಅಥವಾ ಸರಿಪಡಿಸಲು ಸಾಧ್ಯವಾಗಲಿಲ್ಲ. ದಯವಿಟ್ಟು ಮತ್ತೆ ಪ್ರಯತ್ನಿಸಿ.',
  'ml-IN': 'ഈ ചെലവ് രേഖപ്പെടുത്താനോ തിരുത്താനോ കഴിഞ്ഞില്ല. ദയവായി വീണ്ടും ശ്രമിക്കുക.',
  'mr-IN': 'हा खर्च नोंदवता किंवा दुरुस्त करता आला नाही. कृपया पुन्हा प्रयत्न करा.',
  'ta-IN': 'இந்தச் செலவை பதிவு செய்யவோ திருத்தவோ முடியவில்லை. மீண்டும் முயற்சிக்கவும்.',
  'te-IN': 'ఈ ఖర్చును నమోదు చేయడం లేదా సరిచేయడం సాధ్యపడలేదు. దయచేసి మళ్లీ ప్రయత్నించండి.',
} as const;

export async function openExpenses(
  page: Page,
  options: {
    readonly state?: 'ready' | 'loading' | 'error' | 'empty';
    readonly locale?: string;
    readonly items?: readonly MockExpense[];
    readonly onListRequest?: (url: URL) => void;
    readonly postError?: string;
  } = {},
): Promise<void> {
  await mockExternalRequests(page, { authenticated: true, locale: options.locale ?? 'en-IN' });
  const state = options.state ?? 'ready';
  let items = [...(options.items ?? EXPENSES)];
  await page.route('**/api/expenses**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const expenseId = url.pathname.split('/')[3];

    if (state === 'loading' && request.method() === 'GET' && !expenseId) {
      await new Promise((resolve) => setTimeout(resolve, 1_000));
    }
    if (state === 'error') {
      await route.fulfill({
        status: 503,
        contentType: 'application/json',
        body: JSON.stringify({ detail: 'Unable to load expenses right now.' }),
      });
      return;
    }
    if (request.method() === 'GET' && url.pathname.endsWith('/categories')) {
      await fulfillJson(route, [
        { id: 'category-rent', name: 'Office Rent' },
        { id: 'category-travel', name: 'Travel' },
        { id: 'category-supplier', name: 'Supplier Payments' },
      ]);
      return;
    }
    if (request.method() === 'GET' && expenseId) {
      await fulfillJson(route, { ...DETAIL, ...items.find((item) => item.id === expenseId) });
      return;
    }
    if (request.method() === 'POST') {
      if (options.postError) {
        await route.fulfill({
          status: 500,
          contentType: 'application/json',
          body: JSON.stringify({ detail: options.postError }),
        });
        return;
      }
      const body = request.postDataJSON() as Record<string, unknown>;
      const updated = {
        ...DETAIL,
        id: `expense-new-${items.length}`,
        categoryName: body['categoryName'] as string,
        amount: body['amount'] as number,
        paidTo: body['paidTo'] as string,
        description: body['description'] as string | null,
        expenseDate: body['expenseDate'] as string,
      };
      if (expenseId) {
        items = items.map((item) => (item.id === expenseId ? { ...item, isVoided: true } : item));
      }
      items = [updated, ...items];
      await fulfillJson(route, updated);
      return;
    }
    options.onListRequest?.(url);
    await serveExpensePage(route, url, items, state);
  });
  await page.goto('/expenses');
  await waitForStablePage(page);
  await expect(page.locator('.expenses-page')).toBeVisible();
}

async function fulfillJson(route: Route, body: unknown): Promise<void> {
  await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
}

export async function fillExpenseForm(
  page: Page,
  overlay: Locator,
  category: string,
): Promise<void> {
  await overlay.locator('input[formcontrolname="categoryName"]').fill(category);
  await overlay.locator('input[formcontrolname="amount"]').fill('1250');
  await overlay.locator('input[formcontrolname="paidTo"]').fill('Travel Partner');
  await overlay.locator('textarea[formcontrolname="description"]').fill('Client visit');
}

export async function assertOverlayFits(
  page: Page,
  overlay: Locator,
): Promise<void> {
  const bounds = await overlay.locator('.ib-modal').evaluate((element) => {
    const box = element.getBoundingClientRect();
    return { left: box.left, right: box.right, top: box.top, bottom: box.bottom };
  });
  const viewport = await page.evaluate(() => ({ width: innerWidth, height: innerHeight }));
  expect(bounds.left).toBeGreaterThanOrEqual(0);
  expect(bounds.right).toBeLessThanOrEqual(viewport.width);
  expect(bounds.top).toBeGreaterThanOrEqual(0);
  expect(bounds.bottom).toBeLessThanOrEqual(viewport.height);
}

export async function assertNoHorizontalOverflow(page: Page): Promise<void> {
  const dimensions = await page.evaluate(() => ({
    body: document.body.scrollWidth,
    document: document.documentElement.scrollWidth,
    viewport: innerWidth,
  }));
  expect(dimensions.body).toBeLessThanOrEqual(dimensions.viewport + 5);
  expect(dimensions.document).toBeLessThanOrEqual(dimensions.viewport + 5);
}

export function isExpectedExpensePostFailure(failure: {
  readonly kind: string;
  readonly message: string;
  readonly url?: string;
}): boolean {
  if (failure.kind === 'console') {
    return failure.message.includes('status of 500');
  }

  return (
    failure.kind === 'response' &&
    failure.message === 'HTTP 500' &&
    failure.url?.includes('/api/expenses') === true
  );
}

async function serveExpensePage(route: Route, url: URL, items: MockExpense[], state: string) {
  const pageSize = Number(url.searchParams.get('pageSize') ?? 20);
  const pageNumber = Number(url.searchParams.get('page') ?? 1);
  const search = url.searchParams.get('search')?.toLowerCase();
  const status = url.searchParams.get('status') ?? 'all';
  const visibleItems = items
    .filter(
      (item) =>
        (!search ||
          (item.categoryName + ' ' + item.paidTo + ' ' + (item.description ?? ''))
            .toLowerCase()
            .includes(search)) &&
        (status === 'all' || item.isVoided === (status === 'voided')),
    )
    .sort(
      (left, right) =>
        right.expenseDate.localeCompare(left.expenseDate) ||
        (right.createdAt ?? '').localeCompare(left.createdAt ?? '') ||
        right.id.localeCompare(left.id),
    );
  await fulfillJson(route, {
    items:
      state === 'empty'
        ? []
        : visibleItems.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
    totalCount: state === 'empty' ? 0 : visibleItems.length,
    pageNumber,
    pageSize,
  });
}

export function correctionPageItems(): MockExpense[] {
  const items: MockExpense[] = Array.from({ length: 25 }, (_, i) => ({
    id: `expense-${String(i).padStart(2, '0')}`,
    amount: 100,
    categoryName: 'Office Rent',
    paidTo: i < 21 ? `Needle Vendor ${i}` : `Other Vendor ${i}`,
    expenseDate: '2026-07-20',
    isVoided: false,
  }));
  items.push({
    ...items[0],
    id: 'expense-archived',
    paidTo: 'Needle Archived',
    expenseDate: '2026-07-01',
    isVoided: true,
  });
  return items;
}

export async function mockExpensePostFailure(page: Page, onPost: () => void) {
  await mockExternalRequests(page, { authenticated: true, locale: 'en-IN' });

  await page.route('**/api/expenses**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const expenseId = url.pathname.split('/')[3];

    if (request.method() === 'GET' && url.pathname.endsWith('/categories')) {
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([
          { id: 'category-rent', name: 'Office Rent' },
          { id: 'category-travel', name: 'Travel' },
        ]),
      });
      return;
    }

    if (request.method() === 'GET' && expenseId) {
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          ...DETAIL,
          id: 'expense-rent',
          categoryName: 'Office Rent',
          paidTo: 'Original Recipient',
        }),
      });
      return;
    }

    if (request.method() === 'POST') {
      onPost();
      await route.fulfill({
        status: 500,
        contentType: 'application/json',
        body: JSON.stringify({ detail: 'Unable to save expense. Please try again.' }),
      });
      return;
    }

    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        items: [EXPENSES[0]],
        totalCount: 1,
        pageNumber: 1,
        pageSize: 20,
      }),
    });
  });
}
