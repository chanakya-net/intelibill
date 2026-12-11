import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { SHOP_ENDPOINTS } from '../../../core/auth/auth.constants';
import type {
  ApproveItemGstRequest,
  ApproveSellableResultDto,
  ApproveServiceGstRequest,
  BulkGstApplyPreviewDto,
  BulkGstApplyResultDto,
  ExecuteBulkGstApplyRequest,
  GstCatalogueScanDetailsDto,
  GstCatalogueScanRowStatus,
  GstCatalogueScanSummaryDto,
  PendingGstApprovalSummaryDto,
  PreviewBulkGstApplyRequest,
  StartGstCatalogueScanRequest,
} from './gst-catalogue-preparation.models';

@Injectable({ providedIn: 'root' })
export class GstCataloguePreparationService {
  private readonly http = inject(HttpClient);

  getPendingApprovals(shopId: string, limit = 50): Observable<PendingGstApprovalSummaryDto> {
    const params = new HttpParams().set('limit', limit);
    return this.http.get<PendingGstApprovalSummaryDto>(SHOP_ENDPOINTS.gstApprovalPending(shopId), {
      params,
    });
  }

  approveItem(
    shopId: string,
    itemId: string,
    payload: ApproveItemGstRequest,
  ): Observable<ApproveSellableResultDto> {
    return this.http.post<ApproveSellableResultDto>(
      SHOP_ENDPOINTS.approveItemGst(shopId, itemId),
      payload,
    );
  }

  approveService(
    shopId: string,
    serviceId: string,
    payload: ApproveServiceGstRequest,
  ): Observable<ApproveSellableResultDto> {
    return this.http.post<ApproveSellableResultDto>(
      SHOP_ENDPOINTS.approveServiceGst(shopId, serviceId),
      payload,
    );
  }

  startOrResumeScan(
    shopId: string,
    payload: StartGstCatalogueScanRequest = {},
  ): Observable<GstCatalogueScanSummaryDto> {
    return this.http.post<GstCatalogueScanSummaryDto>(
      SHOP_ENDPOINTS.gstCatalogueScans(shopId),
      payload,
    );
  }

  getLatestScan(shopId: string): Observable<GstCatalogueScanSummaryDto | null> {
    return this.http.get<GstCatalogueScanSummaryDto | null>(
      SHOP_ENDPOINTS.gstCatalogueLatestScan(shopId),
    );
  }

  getScanDetails(
    shopId: string,
    scanId: string,
    options: {
      status?: GstCatalogueScanRowStatus | '';
      search?: string;
      page?: number;
      pageSize?: number;
    } = {},
  ): Observable<GstCatalogueScanDetailsDto> {
    let params = new HttpParams()
      .set('page', options.page ?? 1)
      .set('pageSize', options.pageSize ?? 25);
    if (options.status) {
      params = params.set('status', options.status);
    }
    if (options.search?.trim()) {
      params = params.set('search', options.search.trim());
    }
    return this.http.get<GstCatalogueScanDetailsDto>(
      SHOP_ENDPOINTS.gstCatalogueScan(shopId, scanId),
      { params },
    );
  }

  retryUnresolved(
    shopId: string,
    scanId: string,
    includeNeedsReview = false,
  ): Observable<GstCatalogueScanSummaryDto> {
    return this.http.post<GstCatalogueScanSummaryDto>(
      SHOP_ENDPOINTS.gstCatalogueScanRetry(shopId, scanId),
      { includeNeedsReview },
    );
  }

  previewBulkApply(
    shopId: string,
    scanId: string,
    payload: PreviewBulkGstApplyRequest,
  ): Observable<BulkGstApplyPreviewDto> {
    return this.http.post<BulkGstApplyPreviewDto>(
      SHOP_ENDPOINTS.gstCataloguePreviewApply(shopId, scanId),
      payload,
    );
  }

  executeBulkApply(
    shopId: string,
    scanId: string,
    payload: ExecuteBulkGstApplyRequest,
  ): Observable<BulkGstApplyResultDto> {
    return this.http.post<BulkGstApplyResultDto>(
      SHOP_ENDPOINTS.gstCatalogueBulkApply(shopId, scanId),
      payload,
    );
  }
}
