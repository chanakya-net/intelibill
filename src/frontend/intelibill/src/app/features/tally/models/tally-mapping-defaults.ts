import type { TallyBank, TallyExpenseCategory, TallyLedgerMapping } from './tally.models';

export interface TallyMappingDefault extends TallyLedgerMapping {
  readonly sourceName?: string;
}

const SALES_GROUP = 'Sales Accounts';
const PURCHASE_GROUP = 'Purchase Accounts';
const TAX_GROUP = 'Duties & Taxes';
const CASH_GROUP = 'Cash-in-Hand';
const BANK_GROUP = 'Bank Accounts';
const EXPENSE_GROUP = 'Indirect Expenses';
const INCOME_GROUP = 'Indirect Incomes';
const LIABILITY_GROUP = 'Current Liabilities';

export const RATE_ROLES = ['Sales', 'Purchase', 'OutputTax', 'InputTax', 'RcmInputTax', 'RcmOutputLiability'] as const;
export const TAX_HEADS = ['Cgst', 'Sgst', 'Utgst', 'Igst', 'Cess', 'Gst'] as const;

const DEFAULT_LEDGERS: readonly TallyMappingDefault[] = [
  mapping('Sales', 'Sales', SALES_GROUP),
  mapping('SalesExempt', 'Sales Nil-rated', SALES_GROUP, 'NilRated'),
  mapping('SalesExempt', 'Sales Exempt', SALES_GROUP, 'Exempt'),
  mapping('SalesExempt', 'Sales Non-GST', SALES_GROUP, 'NonGst'),
  mapping('Cash', 'Cash', CASH_GROUP),
  mapping('UpiClearing', 'UPI', BANK_GROUP),
  mapping('CardClearing', 'Card', BANK_GROUP),
  mapping('ChequeClearing', 'Cheque Clearing', BANK_GROUP),
  mapping('BankTransferClearing', 'Bank Transfer Clearing', BANK_GROUP),
  mapping('UnknownTender', '', ''),
  mapping('RoundOff', 'Round Off', EXPENSE_GROUP),
  mapping('StoreCreditLiability', 'Credit Note Liability', LIABILITY_GROUP),
  mapping('StoreCreditForfeited', 'Store Credit Forfeited', INCOME_GROUP),
  mapping('StoreCreditVoidClearing', 'Store Credit Void Clearing', LIABILITY_GROUP),
  mapping('RefundClearing', 'Customer Refunds Clearing', LIABILITY_GROUP),
  mapping('SalesReturnAdjustments', 'Sales Return Adjustments', EXPENSE_GROUP),
  mapping('ExpenseUnpaidSource', 'Cash', CASH_GROUP),
  mapping('CashShortExcess', 'Cash Short/Excess', EXPENSE_GROUP),
  mapping('ManualCashCounter', 'Cash Transfers (Suspense)', 'Suspense A/c'),
  mapping('WalkInDebtor', 'Walk-in Customer', 'Sundry Debtors'),
  mapping('CustomerGroup', '', 'Sundry Debtors'),
  mapping('SupplierGroup', '', 'Sundry Creditors'),
];

export const MAPPING_GROUPS: Readonly<Record<string, readonly string[]>> = {
  trading: ['Sales', 'SalesExempt', 'Purchase', 'SalesReturnAdjustments', 'RoundOff', 'CustomerGroup', 'SupplierGroup', 'WalkInDebtor'],
  tax: ['OutputTax', 'InputTax', 'RcmInputTax', 'RcmOutputLiability'],
  tender: ['Cash', 'Bank', 'UpiClearing', 'CardClearing', 'ChequeClearing', 'BankTransferClearing', 'UnknownTender'],
  adjustments: ['ExpenseCategory', 'ExpenseUnpaidSource', 'CashShortExcess', 'ManualCashCounter', 'RefundClearing',
    'StoreCreditLiability', 'StoreCreditForfeited', 'StoreCreditVoidClearing'],
};

export function mappingKey({ role, qualifier }: Pick<TallyLedgerMapping, 'role' | 'qualifier'>): string {
  return `${role}:${qualifier}`;
}

export function isGroupMapping(role: string): boolean {
  return role === 'CustomerGroup' || role === 'SupplierGroup';
}

export function buildMappingDefaults(
  banks: readonly TallyBank[],
  categories: readonly TallyExpenseCategory[],
): TallyMappingDefault[] {
  return [
    ...DEFAULT_LEDGERS,
    ...banks.map(bank => {
      const name = `${bank.bankName} ${bank.accountNumber.slice(-4)}`.trim();
      return { ...mapping('Bank', name, BANK_GROUP, bank.id), sourceName: name };
    }),
    ...categories.map(category => ({
      ...mapping('ExpenseCategory', category.name, EXPENSE_GROUP, category.id), sourceName: category.name,
    })),
  ];
}

export function describeQualifiedDefault(role: string, qualifier: string): TallyMappingDefault | undefined {
  if (role === 'Sales' || role === 'Purchase') {
    if (!qualifier) return undefined;
    return mapping(role, `${role} @${qualifier}%`, role === 'Sales' ? SALES_GROUP : PURCHASE_GROUP, qualifier);
  }

  const [head, rate] = qualifier.split(':');
  if (!head || !rate) return undefined;
  const tax = head === 'Cess' ? head : head.toUpperCase();
  switch (role) {
    case 'OutputTax':
      return mapping(role, `Output ${tax} ${rate}%`, TAX_GROUP, qualifier);
    case 'InputTax':
      return mapping(role, `Input ${tax} ${rate}%`, TAX_GROUP, qualifier);
    case 'RcmInputTax':
      return mapping(role, `Input ${tax} ${rate}% (RCM)`, TAX_GROUP, qualifier);
    case 'RcmOutputLiability':
      return mapping(role, `${tax} RCM Payable ${rate}%`, TAX_GROUP, qualifier);
    default:
      return undefined;
  }
}

function mapping(role: string, ledgerName: string, parentGroup: string, qualifier = ''): TallyMappingDefault {
  return { role, qualifier, ledgerName, parentGroup };
}
