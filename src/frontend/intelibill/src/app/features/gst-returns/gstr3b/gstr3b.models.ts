import type { GstReturnStatus } from '../services/gst-returns.models';

export type Gstr3bView = 'current' | 'filed' | 'prepared';
export type Gstr3bExportFormat = 'xlsx' | 'pdf';

export type Gstr3bRowCode =
  | 'R31a' | 'R31b' | 'R31c' | 'R31d' | 'R31e' | 'R311i' | 'R311ii' | 'R32'
  | 'R4A1' | 'R4A2' | 'R4A3' | 'R4A4' | 'R4A5' | 'R4B1' | 'R4B2' | 'R4C' | 'R4D1' | 'R4D2'
  | 'R5CompExemptNil' | 'R5NonGst' | 'R51' | 'R61';

export type Gstr3bAdjustmentBasis =
  | 'Rule42' | 'Rule43' | 'Section175' | 'Rule37NonPayment' | 'Section164' | 'PlaceOfSupply' | 'Reclaim' | 'Other' | 'RcmOffset';

export interface Gstr3bAmounts {
  readonly taxableValue: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly cess: number;
}

export interface Gstr3bComparison {
  readonly books: Gstr3bAmounts | null;
  readonly autoPopulated: Gstr3bAmounts | null;
  readonly difference: Gstr3bAmounts | null;
  readonly hasDifference: boolean;
}

export interface Gstr3bRow extends Gstr3bComparison {
  readonly code: Gstr3bRowCode;
  readonly allowedBases: readonly Gstr3bAdjustmentBasis[];
  readonly intrastateValue?: number | null;
}

export interface Gstr3bPosRow extends Gstr3bComparison {
  readonly placeOfSupply: string;
  readonly buyerType: string;
}

export interface Gstr3bAdjustment {
  readonly id: string;
  readonly row: Gstr3bRowCode;
  readonly basis: Gstr3bAdjustmentBasis;
  readonly amounts: Gstr3bAmounts;
  readonly reason: string;
  readonly createdBy: string;
  readonly createdAt: string;
  readonly reversesAdjustmentId: string | null;
  readonly rcmDocumentId?: string | null;
  readonly offsetReference?: string | null;
}

export interface Gstr3bReclaim {
  readonly caseId: string;
  readonly billId?: string | null;
  readonly supplierGstin: string | null;
  readonly documentNumber: string;
  readonly amounts: Gstr3bAmounts;
}

export interface Gstr3bRcmDocument {
  readonly id: string;
  readonly documentNumber: string;
  readonly documentDate: string;
}

export interface Gstr3bFigures {
  readonly figuresHash: string;
  readonly rows: readonly Gstr3bRow[];
  readonly posRows: readonly Gstr3bPosRow[];
  readonly adjustments: readonly Gstr3bAdjustment[];
  readonly checklist: readonly { code: string; count: number | null }[];
  readonly gstr1Source: 'Filed' | 'Live' | 'Missing';
  readonly statements: readonly { period: string; version: number; generatedOn: string | null }[];
  readonly onlyInBooks: Gstr3bAmounts | null;
  readonly heldItc?: Gstr3bAmounts | null;
  readonly openCases: Gstr3bAmounts | null;
  readonly unregisteredRcm: Gstr3bAmounts | null;
  readonly reclaimSuggestions: readonly Gstr3bReclaim[];
  readonly rcmDocuments?: readonly Gstr3bRcmDocument[];
  readonly rcmReferences?: readonly { documentNumber: string; missingNumber: boolean; missingDate: boolean }[];
}

export interface Gstr3bWorksheet {
  readonly gstin: string;
  readonly period: string;
  readonly periodStart: string;
  readonly periodEnd: string;
  readonly status: GstReturnStatus;
  readonly current: Gstr3bFigures;
  readonly prepared?: Gstr3bFigures | null;
  readonly filed?: Gstr3bFigures | null;
  readonly preparedHash?: string | null;
  readonly filedHash?: string | null;
  readonly changedSinceFiling: boolean;
  readonly canPrepare: boolean;
  readonly canFile: boolean;
}

export interface Gstr3bAdjustmentInput extends Omit<Gstr3bAmounts, 'taxableValue'> {
  readonly row: Gstr3bRowCode;
  readonly basis: Gstr3bAdjustmentBasis;
  readonly taxableValue?: number;
  readonly rcmDocumentId?: string;
  readonly offsetReference?: string;
  readonly reason: string;
}
