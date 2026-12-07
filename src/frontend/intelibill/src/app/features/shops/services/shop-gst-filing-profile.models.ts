export type GstFilingFrequency = 'Monthly' | 'Quarterly';

export type AggregateTurnoverBand = 'UpToFiveCrore' | 'AboveFiveCrore';

export interface GstFilingProfileRevisionDto {
  readonly revision: number;
  readonly effectiveFrom: string;
  readonly filingFrequency: GstFilingFrequency;
  readonly turnoverBand: AggregateTurnoverBand;
  readonly declaredBy: string;
  readonly declaredAt: string;
  readonly reason: string;
}

export interface GstFilingProfileDto {
  readonly shopId: string;
  readonly registrationDate: string | null;
  readonly latestRevision: number;
  readonly inForceToday: GstFilingProfileRevisionDto | null;
  readonly revisions: readonly GstFilingProfileRevisionDto[];
}

export interface DeclareGstFilingProfileRequest {
  readonly effectiveFrom: string;
  readonly filingFrequency: GstFilingFrequency;
  readonly turnoverBand: AggregateTurnoverBand;
  readonly registrationDate: string | null;
  readonly expectedRevision: number;
  readonly reason: string;
}
