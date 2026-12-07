export const outcomes = ['Matched', 'MatchedWithDifference', 'OnlyIn2B', 'OnlyInBooks', 'DuplicateIn2B', 'GstinMismatch'] as const;
export const imsAdvice = ['Accept', 'Reject', 'Pending', 'NoAction'] as const;
export const amountHeads = ['taxable', 'igst', 'cgst', 'sgst', 'cess', 'documentValue'] as const;
export const ineligibilityReasons = ['Section175', 'NotOurInvoice', 'GoodsNotReceived', 'DuplicateClaim', 'Other'] as const;
export const caseActions = ['LinkToBill', 'BookNewBill', 'MarkIneligible', 'Defer', 'FlagSupplier'] as const;

export type Outcome = typeof outcomes[number];
export type ImsAdvice = typeof imsAdvice[number];
export type Amounts = Readonly<Record<typeof amountHeads[number], number>>;
export type CaseAction = typeof caseActions[number];
export type Ineligibility = typeof ineligibilityReasons[number];
export type CaseStatus = 'Open' | 'Resolved';
export type CaseEventAction = CaseAction | 'AutoResolved' | 'Reopened';
export type ExportKind = 'reconciliation' | 'ims-advice';
export type DocumentKind = 'Invoice' | 'CreditNote' | 'DebitNote' | 'IsdDocument' | 'BillOfEntry';

export interface StatementImport {
  readonly id: string;
  readonly version: number;
  readonly period: string;
  readonly documentCount: number;
  readonly generatedOn: string | null;
  readonly schemaVersion: string | null;
  readonly importedAt: string;
  readonly lastMatchedAt: string | null;
  readonly isCurrent: boolean;
}

export interface Summary {
  readonly period: string;
  readonly recipientGstin: string;
  readonly currentImport: StatementImport | null;
  readonly counts: Readonly<Record<Outcome, number>>;
  readonly portalTotals: Amounts;
  readonly bookTotals: Amounts;
  readonly openCaseCount: number;
  readonly booksChanged: boolean;
  readonly imsCounts: Readonly<Record<ImsAdvice, number>>;
  readonly filed: boolean;
}

export interface StatementDocument {
  readonly id: string;
  readonly documentNumber: string;
  readonly documentDate: string;
  readonly supplierGstin: string | null;
  readonly supplierName: string | null;
  readonly kind: DocumentKind;
  readonly section?: string | null;
  readonly placeOfSupplyStateCode: string | null;
  readonly reverseCharge: boolean;
  readonly itcAvailability?: string | null;
  readonly amounts: Amounts;
}

export interface Match {
  readonly id: string;
  readonly matchKey: string;
  readonly outcome: Outcome;
  readonly lineId: string | null;
  readonly supplierBillId: string | null;
  readonly portal: StatementDocument | null;
  readonly books: StatementDocument | null;
  readonly differences: number | string;
  readonly deltas: Amounts;
  readonly isUserConfirmed: boolean;
  readonly imsAdvice: ImsAdvice;
}

export interface MatchCase {
  readonly id: string;
  readonly period: string;
  readonly matchKey: string;
  readonly status: CaseStatus;
  readonly outcome: Outcome;
  readonly lineId: string | null;
  readonly supplierBillId: string | null;
  readonly supplierGstin: string | null;
  readonly version: number;
  readonly resolution: CaseEventAction | null;
  readonly reason: string | null;
  readonly supplierFlagged: boolean;
  readonly ineligibilityReason: Ineligibility | null;
  readonly deferredToPeriod: string | null;
  readonly linkedSupplierBillId: string | null;
}

export interface CaseEvent {
  readonly id: string;
  readonly action: CaseEventAction;
  readonly fromStatus: CaseStatus | null;
  readonly toStatus: CaseStatus;
  readonly reason: string | null;
  readonly actorUserId: string | null;
  readonly occurredAt: string;
  readonly linkedSupplierBillId: string | null;
}

export interface CaseDetail extends MatchCase {
  readonly portal: StatementDocument | null;
  readonly books: StatementDocument | null;
  readonly differences: number | string;
  readonly deltas: Amounts | null;
  readonly availableActions: readonly CaseAction[];
  readonly events: readonly CaseEvent[];
  readonly portalChoices: readonly StatementDocument[];
}

export interface CaseActionRequest {
  readonly expectedVersion: number;
  readonly action: CaseAction;
  readonly reason: string;
  readonly supplierBillId?: string;
  readonly gstr2bLineId?: string;
  readonly ineligibilityReason?: Ineligibility;

}

export interface Page<T> {
  readonly items: readonly T[];
  readonly total: number;
  readonly page: number;
  readonly pageSize: number;
}

export interface Query {
  readonly page: number;
  readonly pageSize: number;
  readonly outcome?: Outcome;
  readonly status?: CaseStatus;
  readonly supplierGstin?: string;
}
