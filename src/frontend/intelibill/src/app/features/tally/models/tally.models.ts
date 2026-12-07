export const TALLY_EXPORT_SCOPES = ['Masters', 'Vouchers', 'All'] as const;
export const TALLY_INVOICE_MODES = ['AccountsOnly', 'ItemInvoice'] as const;
export const TALLY_WALK_IN_MODES = ['CashLedger', 'WalkInDebtor'] as const;
export const TALLY_SALES_LEDGER_MODES = ['Single', 'ByRate'] as const;
export const TALLY_VOUCHER_TYPES = [
  'Sales', 'CreditNote', 'Purchase', 'DebitNote', 'Receipt', 'Payment', 'Contra', 'Journal', 'StockJournal',
] as const;

export type TallyExportScope = (typeof TALLY_EXPORT_SCOPES)[number];
export type TallyBatchScope = TallyExportScope | 'OpeningBalances';
export type TallyExportMode = 'OnlyNew' | 'Full';

export interface TallyExportRange {
  readonly from: string;
  readonly to: string;
  readonly scope: TallyExportScope;
}

export interface TallyBatchRequest extends TallyExportRange {
  readonly mode: TallyExportMode;
}

export interface TallyExportCounts {
  readonly masterCount: number;
  readonly voucherCount: number;
  readonly alterCount: number;
  readonly cancelCount: number;
}

export interface TallyBatch extends TallyExportCounts {
  readonly id: string;
  readonly scope: TallyBatchScope;
  readonly mode: TallyExportMode;
  readonly from: string;
  readonly to: string;
  readonly requestedAt: string;
  readonly fileName: string;
  readonly canDownload: boolean;
}

export interface TallyHistoryPage {
  readonly items: readonly TallyBatch[];
  readonly nextCursor: string | null;
}

export interface TallyDownload {
  readonly blob: Blob;
  readonly fileName: string;
}

export interface TallyGeneratedDownload extends TallyDownload, TallyExportCounts {
  readonly batchId: string | null;
}

export interface TallyLedgerMapping {
  readonly role: string;
  readonly qualifier: string;
  readonly ledgerName: string;
  readonly parentGroup: string;
}

export interface TallyProfileUpdate {
  readonly companyName: string | null;
  readonly invoiceMode: (typeof TALLY_INVOICE_MODES)[number];
  readonly walkInHandling: (typeof TALLY_WALK_IN_MODES)[number];
  readonly salesLedgerMode: (typeof TALLY_SALES_LEDGER_MODES)[number];
  readonly defaultGodownName: string;
  readonly voucherTypeNames: Readonly<Record<string, string>>;
  readonly version: number;
}

export interface TallyProfile extends TallyProfileUpdate {
  readonly mappings: readonly TallyLedgerMapping[];
}

export interface TallyMappingUpdate {
  readonly version: number;
  readonly mappings: readonly TallyLedgerMapping[];
}

export interface TallyBank {
  readonly id: string;
  readonly bankName: string;
  readonly accountNumber: string;
}

export interface TallyExpenseCategory {
  readonly id: string;
  readonly name: string;
}
