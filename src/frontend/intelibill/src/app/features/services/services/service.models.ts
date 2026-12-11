import {
  EMPTY_GST_GAP_COUNTS,
  type GstCatalogueGap,
  type GstGapCounts,
  type GstSupplyClass,
} from '../../../shared/gst/gst-supply-class';

export interface Service {
  readonly serviceId: string;
  readonly code: string;
  readonly name: string;
  readonly description: string | null;
  readonly price: number;
  readonly hsnCode: string | null;
  readonly supplyClass?: GstSupplyClass;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly isActive: boolean;
}

export interface ServiceQuery {
  readonly search: string;
  readonly includeInactive: boolean;
  readonly gstGap?: GstCatalogueGap | null;
}

export interface ServiceCatalogResponse {
  readonly services: readonly Service[];
  readonly gstGaps: GstGapCounts;
}

export function normalizeServiceCatalogResponse(
  response: ServiceCatalogResponse | readonly Service[] | null | undefined,
): ServiceCatalogResponse {
  if (Array.isArray(response)) {
    return { services: response, gstGaps: EMPTY_GST_GAP_COUNTS };
  }
  const catalog = response as ServiceCatalogResponse | null | undefined;
  return {
    services: catalog?.services ?? [],
    gstGaps: catalog?.gstGaps ?? EMPTY_GST_GAP_COUNTS,
  };
}

export type ServiceStatusFilter = 'all' | 'active' | 'inactive';

export interface ServiceSummary {
  readonly totalServices: number;
  readonly activeServices: number;
  readonly inactiveServices: number;
  readonly totalValue: number;
}

export interface AddServiceRequest {
  readonly name: string;
  readonly description: string | null;
  readonly price: number;
  readonly hsnCode: string | null;
  readonly supplyClass?: GstSupplyClass;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly isActive: boolean;
}

export interface UpdateServiceRequest {
  readonly name: string;
  readonly description: string | null;
  readonly price: number;
  readonly hsnCode?: string | null;
  readonly supplyClass?: GstSupplyClass;
  readonly taxRatePercent?: number;
  readonly taxIncluded?: boolean;
}
