import { observeOnlyShopSetup } from './shop-setup-mock';
import { customerDirectoryResponse } from './party-directory-mock';
import type { Page } from '@playwright/test';
import { getSupplierDefaults, createSupplierRouteHandler } from './suppliers-mock';
import {
  type MockExternalRequestsOptions,
  DEFAULT_BANK_ACCOUNTS,
  DEFAULT_CUSTOMERS,
  cloneCustomerAccounts,
  DEFAULT_CUSTOMER_ACCOUNTS,
  fulfillJson,
  delay,
  fulfillBankAccountError,
  createAccount,
  type MockBankAccount,
  fulfillCustomerError,
  createCustomer,
  type MockCustomer,
  fulfillCustomerAccountError,
  type MockCustomerLedgerEntry,
} from './audit-accounts.fixture';

// eslint-disable-next-line max-lines-per-function -- Keep route registration order and per-test closure state intact.
export async function mockExternalRequests(
  page: Page,
  options: MockExternalRequestsOptions = {},
): Promise<void> {
  if (options.authenticated) {
    await page.addInitScript(
      ({ locale, localStorageEntries, preserveLocalStorage }) => {
        if (!preserveLocalStorage) localStorage.clear();
        sessionStorage.clear();
        // Keep proactive refresh within Chromium's timer range.
        const now = Date.now();
        localStorage.setItem(
          'inventory.auth.session.local',
          JSON.stringify({
            accessToken: 'ui-audit-owner-access',
            refreshToken: 'ui-audit-owner-refresh',
            accessTokenExpiresAt: new Date(now + 60 * 60_000).toISOString(),
            refreshTokenExpiresAt: new Date(now + 24 * 60 * 60_000).toISOString(),
            rememberMe: true,
            user: {
              id: 'ui-audit-owner',
              email: 'owner@ui-audit.example',
              phoneNumber: '+919999999999',
              firstName: 'UI',
              lastName: 'Audit Owner',
              language: locale,
            },
            activeShopId: 'ui-audit-shop',
            shops: [
              {
                shopId: 'ui-audit-shop',
                shopName: 'UI Audit Shop',
                role: 'Owner',
                isDefault: true,
                lastUsedAt: '2099-01-01T00:00:00.000Z',
              },
            ],
          }),
        );
        localStorage.setItem('inventory.preferences.language', locale);
        Object.entries(localStorageEntries).forEach(([key, value]) =>
          localStorage.setItem(key, value),
        );
      },
      {
        locale: options.locale ?? 'en-IN',
        localStorageEntries: options.localStorageEntries ?? {},
        preserveLocalStorage: options.preserveLocalStorage ?? false,
      },
    );
  }

  let accounts = [
    ...(options.accounts ?? (options.returnEmptyAccounts ? [] : DEFAULT_BANK_ACCOUNTS)),
  ];
  const listState = options.bankAccountsState ?? 'ready';

  let customers = [
    ...(options.customers ?? (options.returnEmptyCustomers ? [] : DEFAULT_CUSTOMERS)),
  ];
  const customersListState = options.customersState ?? 'ready';
  let customerAccounts = cloneCustomerAccounts({
    ...DEFAULT_CUSTOMER_ACCOUNTS,
    ...options.customerAccounts,
  });

  const { suppliers, supplierDetails } = getSupplierDefaults(options.supplierMock ?? {});
  const mutableSupplierState = { suppliers, supplierDetails };
  const handleSupplierRoute = createSupplierRouteHandler(
    mutableSupplierState,
    options.supplierMock ?? {},
  );

  await page.routeWebSocket('ws://localhost:5277/**', (webSocket) => {
    webSocket.onMessage((message) => {
      if (typeof message === 'string' && message.includes('"protocol"')) {
        webSocket.send('{}\u001e');
      }
    });
  });

  // eslint-disable-next-line complexity, max-lines-per-function -- Preserve request matching order and shared mock state.
  await page.route('**/*', async (route) => {
    const requestUrl = new URL(route.request().url());
    const isLocalApp =
      (requestUrl.hostname === '127.0.0.1' || requestUrl.hostname === 'localhost') &&
      requestUrl.port !== '5277';

    if (isLocalApp || requestUrl.protocol === 'data:') {
      await route.continue();
      return;
    }

    if (requestUrl.pathname.endsWith('/negotiate')) {
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          connectionId: 'ui-audit',
          connectionToken: 'ui-audit',
          negotiateVersion: 1,
          availableTransports: [{ transport: 'WebSockets', transferFormats: ['Text'] }],
        }),
      });
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/auth/phone/availability') {
      await fulfillJson(route, { enabled: false });
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/auth/sign-in-methods') {
      await fulfillJson(route, { hasPassword: true });
      return;
    }

    if (
      route.request().method() === 'GET' &&
      /^\/api\/licensing\/shops\/[^/]+\/status$/.test(requestUrl.pathname)
    ) {
      const shopId = requestUrl.pathname.split('/')[4] ?? 'ui-audit-shop';
      await fulfillJson(route, {
        schemaVersion: 1,
        shopId,
        evaluatedAt: '2026-07-29T00:00:00.000Z',
        state: 'Active',
        term: {
          termId: 'term-ui-audit',
          state: 'Active',
          evidenceState: 'Complete',
          basis: 'Paid',
          billingPeriod: 'Month',
          timeZone: 'Asia/Kolkata',
          startsAt: '2026-07-01T00:00:00.000Z',
          paidThrough: '2099-01-01T00:00:00.000Z',
          graceEndsAt: '2099-01-08T00:00:00.000Z',
          accessEndsAt: '2099-01-08T00:00:00.000Z',
          nextDeadline: '2099-01-01T00:00:00.000Z',
          nextPeriodEndsAt: null,
          coverageMode: 'Independent',
          purchasedCapacity: 1,
          memberAllowance: 5,
          sourceReference: 'ui-audit',
          developmentFixture: false,
          commercial: null,
        },
        accountId: null,
        observeOnly: true,
        entitlementSynchronization: 'NotAvailable',
        paymentVerification: 'NotAvailable',
      });
      return;
    }

    if (
      route.request().method() === 'GET' &&
      /^\/api\/licensing\/shops\/[^/]+\/notices$/.test(requestUrl.pathname)
    ) {
      const shopId = requestUrl.pathname.split('/')[4] ?? 'ui-audit-shop';
      await fulfillJson(route, {
        schemaVersion: 1,
        shopId,
        evaluatedAt: '2026-07-29T00:00:00.000Z',
        notices: [],
        nextDueAt: null,
        nextCursor: null,
      });
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/tills/capabilities') {
      await fulfillJson(route, {
        enabled: false,
        mixedTenderEnabled: false,
        businessDate: '2026-07-29',
      });
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/shops/me') {
      await fulfillJson(route, [
        {
          shopId: 'ui-audit-shop',
          shopName: 'UI Audit Shop',
          role: 'Owner',
          isDefault: true,
          lastUsedAt: '2099-01-01T00:00:00.000Z',
        },
      ]);
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/shops/ui-audit-shop') {
      await fulfillJson(route, {
        shopId: 'ui-audit-shop',
        setupAccess: observeOnlyShopSetup('ui-audit-shop'),
        name: 'UI Audit Shop',
        address: '123 Deterministic Audit Avenue',
        city: 'Bengaluru',
        state: 'Karnataka',
        pincode: '560001',
        contactPerson: 'UI Audit Owner',
        mobileNumber: '+919999999999',
        gstNumber: '29ABCDE1234F1Z5',
        canUseGstReturns: true,
        bankName: 'Audit Bank',
        bankAccountNumber: '1234567890',
        bankAccountType: 'Current',
        ifscCode: 'AUDT0000001',
        accountHolderName: 'UI Audit Shop',
        logoUrl: null,
        members: [],
      });
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/ping') {
      await fulfillJson(route, { serverTime: '2099-01-01T00:00:00.000Z' });
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/items/stream') {
      await route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' });
      return;
    }

    if (route.request().method() === 'GET' && requestUrl.pathname === '/api/exports/jobs') {
      await fulfillJson(route, { items: [], nextCursor: null });
      return;
    }

    if (requestUrl.pathname === '/api/bank-accounts') {
      if (route.request().method() === 'GET') {
        if (listState === 'loading') await delay(1_000);
        if (listState === 'error') {
          await fulfillBankAccountError(route, options.bankAccountErrorStatus ?? 503);
          return;
        }
        await fulfillJson(route, accounts);
        return;
      }
      if (route.request().method() === 'POST') {
        const account = createAccount(route.request(), accounts.length + 1);
        accounts = [...accounts, account];
        await fulfillJson(route, account);
        return;
      }
    }

    const accountId = requestUrl.pathname.match(/^\/api\/bank-accounts\/([^/]+)$/)?.[1];
    if (accountId && route.request().method() === 'PUT') {
      const payload = route.request().postDataJSON() as Partial<MockBankAccount>;
      const account = {
        ...accounts.find((item) => item.id === accountId),
        ...payload,
        id: accountId,
      } as MockBankAccount;
      accounts = accounts.map((item) => (item.id === accountId ? account : item));
      await fulfillJson(route, account);
      return;
    }
    if (accountId && route.request().method() === 'DELETE') {
      accounts = accounts.filter((item) => item.id !== accountId);
      await route.fulfill({ status: 204 });
      return;
    }
    if (requestUrl.pathname.startsWith('/api/bank-accounts/')) {
      await route.fulfill({ status: 404, contentType: 'application/json', body: '{}' });
      return;
    }

    if (['/api/customers', '/api/customers/directory'].includes(requestUrl.pathname)) {
      if (route.request().method() === 'GET') {
        if (customersListState === 'loading') await delay(1_000);
        if (customersListState === 'error') {
          await fulfillCustomerError(route, options.customersErrorStatus ?? 503);
          return;
        }
        await fulfillJson(
          route,
          requestUrl.pathname.endsWith('/directory')
            ? customerDirectoryResponse(customers, requestUrl)
            : customers,
        );
        return;
      }
      if (route.request().method() === 'POST') {
        const customer = createCustomer(route.request(), customers.length + 1);
        customers = [...customers, customer];
        await fulfillJson(route, customer);
        return;
      }
    }

    const customerId = requestUrl.pathname.match(/^\/api\/customers\/([^/]+)$/)?.[1];
    if (customerId && route.request().method() === 'GET') {
      const customer = customers.find((item) => item.customerId === customerId);
      if (customer) await fulfillJson(route, customer);
      else await route.fulfill({ status: 404, contentType: 'application/json', body: '{}' });
      return;
    }
    if (customerId && route.request().method() === 'PUT') {
      const payload = route.request().postDataJSON() as Partial<MockCustomer>;
      const customer = {
        ...customers.find((item) => item.customerId === customerId),
        ...payload,
        customerId,
      } as MockCustomer;
      customers = customers.map((item) => (item.customerId === customerId ? customer : item));
      await fulfillJson(route, customer);
      return;
    }
    if (customerId && route.request().method() === 'DELETE') {
      customers = customers.filter((item) => item.customerId !== customerId);
      await route.fulfill({ status: 204 });
      return;
    }

    const accountMatch = requestUrl.pathname.match(/^\/api\/customers\/([^/]+)\/account$/);
    if (accountMatch?.[1]) {
      if (options.customerAccountError) {
        await fulfillCustomerAccountError(route, options.customerAccountError);
        return;
      }
      const id = accountMatch[1];
      const account = customerAccounts[id];
      if (account) {
        await fulfillJson(route, account);
        return;
      }
    }

    const paymentMatch = requestUrl.pathname.match(/^\/api\/customers\/([^/]+)\/payments$/);
    if (paymentMatch?.[1] && route.request().method() === 'POST') {
      const customerId = paymentMatch[1];
      if (options.customerPaymentError) {
        await route.fulfill({
          status: options.customerPaymentError,
          contentType: 'application/json',
          body: JSON.stringify({ title: 'Payment.Failed' }),
        });
        return;
      }
      const account = customerAccounts[customerId];
      if (account && account.ledgerEntries.length > 0) {
        const payload = route.request().postDataJSON() as { amount?: number };
        const newEntry: MockCustomerLedgerEntry = {
          entryId: `payment-${Date.now()}`,
          saleId: null,
          entryType: 1,
          amount: payload.amount ?? 0,
          entryDate: new Date().toISOString(),
          notes: 'Payment submitted',
          runningBalance: Math.max(0, account.outstandingDue - (payload.amount ?? 0)),
        };
        customerAccounts = {
          ...customerAccounts,
          [customerId]: {
            ...account,
            outstandingDue: newEntry.runningBalance,
            ledgerEntries: [...account.ledgerEntries, newEntry],
            paymentHistory: [...account.paymentHistory, newEntry],
          },
        };
        await fulfillJson(route, newEntry);
        return;
      }
    }

    if (
      requestUrl.pathname.startsWith('/api/customers/') &&
      !requestUrl.pathname.includes('/account') &&
      !requestUrl.pathname.includes('/payments')
    ) {
      await route.fulfill({ status: 404, contentType: 'application/json', body: '{}' });
      return;
    }

    if (await handleSupplierRoute(route)) {
      return;
    }

    await route.fulfill({ status: 200, contentType: 'text/plain', body: '' });
  });
}
