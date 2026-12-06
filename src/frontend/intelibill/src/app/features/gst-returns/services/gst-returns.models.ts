export type GstReturnType = 'Gstr1' | 'Iff' | 'Gstr3b';
export type GstReturnSlug = 'gstr1' | 'iff' | 'gstr3b';
export type Gstr1ReturnSlug = 'gstr1' | 'iff';
export type GstPeriodKind = 'Month' | 'Quarter';
export type GstReturnStatus = 'Open' | 'Prepared' | 'Filed';
export type GstFilingFrequency = 'Monthly' | 'Quarterly';
export type GstShopTaxRegime = 'Regular' | 'Composition' | 'Unregistered' | 'NotDeclared';
export type GstReturnEventAction = 'Prepared' | 'Filed' | 'PostingReopenAcknowledged';
export type Gstr1ExportFormat = 'json' | 'xlsx';

export type Gstr1SectionId =
  | 'b2b'
  | 'b2cl'
  | 'b2cs'
  | 'cdnr'
  | 'cdnur'
  | 'exemp'
  | 'hsnB2b'
  | 'hsnB2c'
  | 'docs';

export type Gstr1ChecklistSeverity = 'Blocking' | 'Warning' | 'Info';

export type Gstr1ChecklistCode =
  | 'SnapshotlessSales'
  | 'MissingHsn'
  | 'InvalidBuyerGstin'
  | 'PeriodNotEnded'
  | 'GstinChangedInPeriod'
  | 'NeedsClassReview'
  | 'CreditNoteTimeLimit'
  | 'NumberingGaps'
  | 'PreviousPeriodNotFiled'
  | 'CarriedForward'
  | 'RefusedSupplyTypes'
  | 'UnprojectedSales';

export interface GstReturnPeriodSummaryDto {
  readonly returnType: GstReturnType;
  readonly periodKind: GstPeriodKind;
  readonly period: string;
  readonly periodStart: string;
  readonly periodEnd: string;
  readonly status: GstReturnStatus;
  readonly preparedAt: string | null;
  readonly preparedHash: string | null;
  readonly filedAt: string | null;
  readonly filedOn: string | null;
  readonly arn: string | null;
  readonly filedHash: string | null;
  readonly carriedForwardCount: number;
}

export interface GstReturnPeriodsOverviewDto {
  readonly fiscalYear: number;
  readonly applicable: boolean;
  readonly taxRegime: GstShopTaxRegime;
  readonly gstin: string | null;
  readonly filingFrequency: GstFilingFrequency | null;
  readonly periods: readonly GstReturnPeriodSummaryDto[];
}

export interface GstReturnPeriodEventDto {
  readonly id: string;
  readonly action: GstReturnEventAction;
  readonly hash: string | null;
  readonly arn: string | null;
  readonly reason: string | null;
  readonly actorUserId: string;
  readonly occurredAt: string;
}

export interface GstReturnPeriodDetailDto extends GstReturnPeriodSummaryDto {
  readonly gstin: string;
  readonly events: readonly GstReturnPeriodEventDto[];
}

export interface PrepareGstReturnRequest {
  readonly expectedHash: string;
  readonly operationKey: string;
}

export interface FileGstReturnRequest {
  readonly expectedHash: string;
  readonly arn: string;
  readonly filedOn: string;
  readonly operationKey: string;
}

export interface Gstr1TotalsDto {
  readonly taxableValue: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
  readonly documentCount: number;
}

export interface Gstr1SectionCountsDto {
  readonly b2b: number;
  readonly b2cl: number;
  readonly b2cs: number;
  readonly cdnr: number;
  readonly cdnur: number;
  readonly exemp: number;
  readonly hsnB2b: number;
  readonly hsnB2c: number;
  readonly docs: number;
}

export interface Gstr1B2bRowDto {
  readonly recipientGstin: string;
  readonly recipientName: string | null;
  readonly invoiceNumber: string;
  readonly invoiceDate: string;
  readonly invoiceValue: number;
  readonly placeOfSupply: string;
  readonly rate: number;
  readonly taxableValue: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
  readonly carriedForwardFrom: string | null;
}

export interface Gstr1B2clRowDto {
  readonly invoiceNumber: string;
  readonly invoiceDate: string;
  readonly invoiceValue: number;
  readonly placeOfSupply: string;
  readonly rate: number;
  readonly taxableValue: number;
  readonly igst: number;
  readonly cess: number;
  readonly carriedForwardFrom: string | null;
}

export interface Gstr1B2csRowDto {
  readonly supplyType: 'INTRA' | 'INTER';
  readonly placeOfSupply: string;
  readonly rate: number;
  readonly taxableValue: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
}

export interface Gstr1CdnrRowDto {
  readonly recipientGstin: string;
  readonly recipientName: string | null;
  readonly noteNumber: string;
  readonly noteDate: string;
  readonly noteValue: number;
  readonly placeOfSupply: string;
  readonly rate: number;
  readonly taxableValue: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
  readonly carriedForwardFrom: string | null;
}

export interface Gstr1CdnurRowDto {
  readonly supplyCategory: string;
  readonly noteNumber: string;
  readonly noteDate: string;
  readonly noteValue: number;
  readonly placeOfSupply: string;
  readonly rate: number;
  readonly taxableValue: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
  readonly carriedForwardFrom: string | null;
}

export interface Gstr1ExempRowDto {
  readonly supplyType: 'INTRB2B' | 'INTRAB2B' | 'INTRB2C' | 'INTRAB2C';
  readonly nilRated: number;
  readonly exempt: number;
  readonly nonGst: number;
}

export interface Gstr1HsnRowDto {
  readonly hsn: string;
  readonly description: string;
  readonly uqc: string;
  readonly quantity: number;
  readonly rate: number;
  readonly taxableValue: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
}

export interface Gstr1DocsRowDto {
  readonly documentType: string;
  readonly series: string;
  readonly from: string;
  readonly to: string;
  readonly totalCount: number;
  readonly cancelledCount: number;
  readonly netIssuedCount: number;
}

export interface Gstr1SectionsDto {
  readonly b2b: readonly Gstr1B2bRowDto[];
  readonly b2cl: readonly Gstr1B2clRowDto[];
  readonly b2cs: readonly Gstr1B2csRowDto[];
  readonly cdnr: readonly Gstr1CdnrRowDto[];
  readonly cdnur: readonly Gstr1CdnurRowDto[];
  readonly exemp: readonly Gstr1ExempRowDto[];
  readonly hsnB2b: readonly Gstr1HsnRowDto[];
  readonly hsnB2c: readonly Gstr1HsnRowDto[];
  readonly docs: readonly Gstr1DocsRowDto[];
}

export interface Gstr1ChecklistItemDto {
  readonly code: Gstr1ChecklistCode;
  readonly severity: Gstr1ChecklistSeverity;
  readonly count: number;
  readonly samples: readonly string[];
}

export interface Gstr1SummaryDto {
  readonly returnType: 'Gstr1' | 'Iff';
  readonly periodKind: GstPeriodKind;
  readonly period: string;
  readonly periodStart: string;
  readonly periodEnd: string;
  readonly fp: string;
  readonly gstin: string;
  readonly filingFrequency: GstFilingFrequency;
  readonly status: GstReturnStatus;
  readonly preparedAt: string | null;
  readonly preparedHash: string | null;
  readonly filedAt: string | null;
  readonly filedOn: string | null;
  readonly arn: string | null;
  readonly figuresHash: string;
  readonly isDraft: boolean;
  readonly carriedForwardCount: number;
  readonly unprojectedSalesCount: number;
  readonly totals: Gstr1TotalsDto;
  readonly sectionCounts: Gstr1SectionCountsDto;
  readonly sections: Gstr1SectionsDto;
  readonly checklist: readonly Gstr1ChecklistItemDto[];
}

export interface UndocumentedSaleDto {
  readonly saleId: string;
  readonly invoiceNumber: string;
  readonly businessDate: string;
  readonly total: number;
  readonly source: string;
  readonly reviewIssueId: string | null;
  readonly reasonCode: string | null;
}

export interface GstOutwardLedgerGapsDto {
  readonly undocumented: readonly UndocumentedSaleDto[];
  readonly unprojectedSales: number;
}

export interface GstOutwardBackfillResultDto {
  readonly salesProjected: number;
  readonly linesWritten: number;
  readonly moreRemaining: boolean;
}

export const GST_ARN_PATTERN = /^[A-Z]{2}[0-9]{2}[0-9]{4}[0-9]{6}[A-Z0-9]$/;
export const GSTR1_SECTION_ORDER: readonly Gstr1SectionId[] = [
  'b2b',
  'b2cl',
  'b2cs',
  'cdnr',
  'cdnur',
  'exemp',
  'hsnB2b',
  'hsnB2c',
  'docs',
];

const SLUG_BY_TYPE: Readonly<Record<GstReturnType, GstReturnSlug>> = {
  Gstr1: 'gstr1',
  Iff: 'iff',
  Gstr3b: 'gstr3b',
};

export function toGstReturnSlug(returnType: GstReturnType): GstReturnSlug {
  return SLUG_BY_TYPE[returnType];
}

export function normalizeGstr1Slug(value: string | null | undefined): Gstr1ReturnSlug {
  return value?.trim().toLowerCase() === 'iff' ? 'iff' : 'gstr1';
}

export function currentIndianFiscalYear(today = new Date()): number {
  const year = today.getFullYear();
  const month = today.getMonth() + 1;
  return month >= 4 ? year : year - 1;
}

export function defaultGstPeriodMonth(today = new Date()): string {
  const previousMonth = new Date(today.getFullYear(), today.getMonth() - 1, 1);
  const year = previousMonth.getFullYear();
  const month = String(previousMonth.getMonth() + 1).padStart(2, '0');
  return `${year}-${month}`;
}

export function isValidPeriodMonth(value: string | null | undefined): value is string {
  return typeof value === 'string' && /^\d{4}-(?:0[1-9]|1[0-2])$/.test(value.trim());
}

export function isValidGstArn(value: string | null | undefined): boolean {
  if (typeof value !== 'string') {
    return false;
  }
  const normalized = value.trim().toUpperCase();
  return normalized.length === 15 && GST_ARN_PATTERN.test(normalized);
}

export function formatHashPrefix(hash: string | null | undefined): string {
  if (!hash) {
    return '—';
  }
  return hash.slice(0, 12);
}
