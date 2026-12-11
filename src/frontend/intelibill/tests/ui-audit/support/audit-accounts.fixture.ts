import type { Route, Request } from '@playwright/test';
import type { SupplierMockOptions } from './suppliers-mock';

export interface MockExternalRequestsOptions {
  readonly returnEmptyAccounts?: boolean;
  readonly authenticated?: boolean;
  readonly locale?: string;
  readonly localStorageEntries?: Readonly<Record<string, string>>;
  readonly preserveLocalStorage?: boolean;
  readonly accounts?: readonly MockBankAccount[];
  readonly bankAccountsState?: 'ready' | 'loading' | 'error';
  readonly bankAccountErrorStatus?: number;
  readonly returnEmptyCustomers?: boolean;
  readonly customers?: readonly MockCustomer[];
  readonly customersState?: 'ready' | 'loading' | 'error';
  readonly customersErrorStatus?: number;
  readonly customerAccounts?: Record<string, MockCustomerAccount>;
  readonly customerAccountError?: number;
  readonly customerPaymentError?: number;
  readonly supplierMock?: SupplierMockOptions;
}

export interface MockCustomer {
  readonly customerId: string;
  readonly name: string;
  readonly phoneNumber: string;
  readonly address: string | null;
  readonly isActive: boolean;
  readonly creditLimit: number;
  readonly purchaseCount: number;
  readonly lifetimeRevenue: number;
  readonly currentMonthRevenue: number;
  readonly outstandingDue?: number;
}

export interface MockBankAccount {
  readonly id: string;
  readonly bankName: string;
  readonly accountNumber: string;
  readonly accountType: string | null;
  readonly ifscCode: string | null;
  readonly accountHolderName: string | null;
}

export const DEFAULT_BANK_ACCOUNTS: readonly MockBankAccount[] = [
  {
    id: '1',
    bankName: 'HDFC Bank',
    accountNumber: '1234567890123456',
    accountType: 'Savings',
    ifscCode: 'HDFC0001234',
    accountHolderName: 'John Doe',
  },
  {
    id: '2',
    bankName: 'ICICI Bank',
    accountNumber: '9876543210987654',
    accountType: 'Current',
    ifscCode: 'ICIC0005678',
    accountHolderName: 'Jane Smith',
  },
];

export const DEFAULT_CUSTOMERS: readonly MockCustomer[] = [
  {
    customerId: '1',
    name: 'John Doe',
    phoneNumber: '+91-9876543210',
    address: '123 Main St, Bengaluru',
    isActive: true,
    creditLimit: 50000,
    purchaseCount: 10,
    lifetimeRevenue: 150000,
    currentMonthRevenue: 5000,
    outstandingDue: 2000,
  },
  {
    customerId: '2',
    name: 'Jane Smith',
    phoneNumber: '+91-9123456789',
    address: '456 Oak Avenue, Pune',
    isActive: true,
    creditLimit: 75000,
    purchaseCount: 25,
    lifetimeRevenue: 350000,
    currentMonthRevenue: 12000,
    outstandingDue: 5000,
  },
];

export const DEFAULT_CUSTOMER_ACCOUNTS: Readonly<Record<string, MockCustomerAccount>> = {
  '1': {
    customerId: '1',
    name: 'John Doe',
    phoneNumber: '+91-9876543210',
    outstandingDue: 2000,
    sales: [
      {
        saleId: 'sale-1',
        invoiceNumber: 'INV-001',
        paymentMethod: 0,
        soldAt: '2025-01-15T10:30:00Z',
        paidAmount: 8000,
        dueAmount: 2000,
        totalAmount: 10000,
      },
      {
        saleId: 'sale-2',
        invoiceNumber: 'INV-002',
        paymentMethod: 1,
        soldAt: '2025-02-20T14:45:00Z',
        paidAmount: 15000,
        dueAmount: 0,
        totalAmount: 15000,
      },
    ],
    ledgerEntries: [
      {
        entryId: 'ledger-1',
        saleId: 'sale-1',
        entryType: 0,
        amount: 10000,
        entryDate: '2025-01-15T10:30:00Z',
        notes: 'Initial sale',
        runningBalance: 10000,
      },
      {
        entryId: 'ledger-2',
        saleId: null,
        entryType: 1,
        amount: 8000,
        entryDate: '2025-01-20T11:00:00Z',
        notes: 'Partial payment',
        runningBalance: 2000,
      },
    ],
    paymentHistory: [
      {
        entryId: 'payment-1',
        saleId: null,
        entryType: 1,
        amount: 8000,
        entryDate: '2025-01-20T11:00:00Z',
        notes: 'Bank transfer',
        runningBalance: 2000,
      },
    ],
  },
  '2': {
    customerId: '2',
    name: 'Jane Smith',
    phoneNumber: '+91-9123456789',
    outstandingDue: 5000,
    sales: [
      {
        saleId: 'sale-3',
        invoiceNumber: 'INV-003',
        paymentMethod: 0,
        soldAt: '2025-02-10T09:15:00Z',
        paidAmount: 20000,
        dueAmount: 5000,
        totalAmount: 25000,
      },
    ],
    ledgerEntries: [
      {
        entryId: 'ledger-3',
        saleId: 'sale-3',
        entryType: 0,
        amount: 25000,
        entryDate: '2025-02-10T09:15:00Z',
        notes: 'Bulk order',
        runningBalance: 25000,
      },
      {
        entryId: 'ledger-4',
        saleId: null,
        entryType: 1,
        amount: 20000,
        entryDate: '2025-02-15T15:30:00Z',
        notes: 'Advance payment',
        runningBalance: 5000,
      },
    ],
    paymentHistory: [
      {
        entryId: 'payment-2',
        saleId: null,
        entryType: 1,
        amount: 20000,
        entryDate: '2025-02-15T15:30:00Z',
        notes: 'Cheque deposit',
        runningBalance: 5000,
      },
    ],
  },
};

export interface MockCustomerAccount {
  readonly customerId: string;
  readonly name: string;
  readonly phoneNumber: string;
  readonly outstandingDue: number;
  readonly sales: readonly MockCustomerAccountSale[];
  readonly ledgerEntries: readonly MockCustomerLedgerEntry[];
  readonly paymentHistory: readonly MockCustomerLedgerEntry[];
}

export interface MockCustomerAccountSale {
  readonly saleId: string;
  readonly invoiceNumber: string;
  readonly paymentMethod: number;
  readonly soldAt: string;
  readonly paidAmount: number;
  readonly dueAmount: number;
  readonly totalAmount: number;
}

export interface MockCustomerLedgerEntry {
  readonly entryId: string;
  readonly saleId: string | null;
  readonly entryType: number;
  readonly amount: number;
  readonly entryDate: string;
  readonly notes: string | null;
  readonly runningBalance: number;
}

export function createAccount(request: Request, sequence: number): MockBankAccount {
  const payload = request.postDataJSON() as Omit<MockBankAccount, 'id'>;
  return { ...payload, id: `created-${sequence}` };
}

export function createCustomer(request: Request, sequence: number): MockCustomer {
  const payload = request.postDataJSON() as Omit<MockCustomer, 'customerId'>;
  return { ...payload, customerId: `created-${sequence}` };
}

export function cloneCustomerAccounts(
  accounts: Readonly<Record<string, MockCustomerAccount>>,
): Record<string, MockCustomerAccount> {
  return Object.fromEntries(
    Object.entries(accounts).map(([customerId, account]) => [
      customerId,
      {
        ...account,
        sales: [...account.sales],
        ledgerEntries: [...account.ledgerEntries],
        paymentHistory: [...account.paymentHistory],
      },
    ]),
  );
}

export async function fulfillBankAccountError(
  route: Route,
  status: number,
): Promise<void> {
  await route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify({ title: 'BankAccounts.LoadFailed' }),
  });
}

export async function fulfillCustomerError(
  route: Route,
  status: number,
): Promise<void> {
  await route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify({ title: 'Customers.LoadFailed' }),
  });
}

export async function fulfillCustomerAccountError(
  route: Route,
  status: number,
): Promise<void> {
  await route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify({ detail: 'Unable to load customer account right now.' }),
  });
}

export async function fulfillJson(route: Route, body: unknown): Promise<void> {
  await route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });
}

export async function delay(milliseconds: number): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve, milliseconds));
}
