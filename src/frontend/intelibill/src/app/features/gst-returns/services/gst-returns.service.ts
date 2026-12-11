import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { type Observable, finalize } from 'rxjs';

import { GST_RETURN_ENDPOINTS } from '../../../core/auth/auth.constants';
import { scopedRequestContext } from '../../../core/context/scoped-request';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { FinancialOperationIntentService, type FinancialOperationScope } from '../../../core/services/financial-operation-intent.service';
import type {
  FileGstReturnRequest,
  GstReturnPeriodDetailDto,
  GstReturnPeriodsOverviewDto,
  GstReturnSlug,
  PrepareGstReturnRequest,
} from './gst-returns.models';

export interface FileGstReturnInput {
  readonly expectedHash: string;
  readonly arn: string;
  readonly filedOn: string;
}

interface PrepareIntentPayload {
  readonly returnType: GstReturnSlug;
  readonly period: string;
  readonly expectedHash: string;
}

interface FileIntentPayload {
  readonly returnType: GstReturnSlug;
  readonly period: string;
  readonly expectedHash: string;
  readonly arn: string;
  readonly filedOn: string;
}

@Injectable({ providedIn: 'root' })
export class GstReturnsService {
  private readonly http = inject(HttpClient);
  private readonly intents = inject(FinancialOperationIntentService);
  private readonly shopContext = inject(ShopContextService);

  getPeriods(fiscalYear: number): Observable<GstReturnPeriodsOverviewDto> {
    const params = new HttpParams().set('fiscalYear', String(fiscalYear));
    return this.http.get<GstReturnPeriodsOverviewDto>(GST_RETURN_ENDPOINTS.periods, { params });
  }

  getPeriodDetail(
    returnType: GstReturnSlug,
    period: string,
  ): Observable<GstReturnPeriodDetailDto> {
    return this.http.get<GstReturnPeriodDetailDto>(
      GST_RETURN_ENDPOINTS.detail(returnType, period),
    );
  }

  prepareReturn(
    returnType: GstReturnSlug,
    period: string,
    expectedHash: string,
  ): Observable<GstReturnPeriodDetailDto> {
    const scope = this.currentScope();
    const targetId = `${returnType}:${period}`;
    const payload: PrepareIntentPayload = { returnType, period, expectedHash };

    if (!scope) {
      const request: PrepareGstReturnRequest = {
        expectedHash,
        operationKey: `gst-return-prepare-${crypto.randomUUID()}`,
      };
      return this.http.post<GstReturnPeriodDetailDto>(
        GST_RETURN_ENDPOINTS.prepare(returnType, period),
        request,
      );
    }

    const existing = this.intents.pending<PrepareIntentPayload>(
      scope,
      'gst-return-prepare',
      targetId,
    );
    const intent =
      existing && existing.payload.expectedHash === expectedHash
        ? existing
        : this.intents.prepare(scope, 'gst-return-prepare', targetId, payload);

    const mutation = this.shopContext.beginMutation();
    return this.intents
      .send<PrepareIntentPayload, GstReturnPeriodDetailDto>(
        scope,
        intent,
        (frozenPayload, operationKey) => {
          const body: PrepareGstReturnRequest = {
            expectedHash: frozenPayload.expectedHash,
            operationKey,
          };
          return this.http.post<GstReturnPeriodDetailDto>(
            GST_RETURN_ENDPOINTS.prepare(frozenPayload.returnType, frozenPayload.period),
            body,
            { context: scopedRequestContext(scope) },
          );
        },
      )
      .pipe(finalize(() => mutation.release()));
  }

  fileReturn(
    returnType: GstReturnSlug,
    period: string,
    input: FileGstReturnInput,
  ): Observable<GstReturnPeriodDetailDto> {
    const scope = this.currentScope();
    const normalizedArn = input.arn.trim().toUpperCase();
    const targetId = `${returnType}:${period}`;
    const payload: FileIntentPayload = {
      returnType,
      period,
      expectedHash: input.expectedHash,
      arn: normalizedArn,
      filedOn: input.filedOn,
    };

    if (!scope) {
      const request: FileGstReturnRequest = {
        expectedHash: input.expectedHash,
        arn: normalizedArn,
        filedOn: input.filedOn,
        operationKey: `gst-return-file-${crypto.randomUUID()}`,
      };
      return this.http.post<GstReturnPeriodDetailDto>(
        GST_RETURN_ENDPOINTS.file(returnType, period),
        request,
      );
    }

    const existing = this.intents.pending<FileIntentPayload>(scope, 'gst-return-file', targetId);
    const matchesExisting =
      existing !== null &&
      existing.payload.expectedHash === payload.expectedHash &&
      existing.payload.arn === payload.arn &&
      existing.payload.filedOn === payload.filedOn;
    const intent = matchesExisting
      ? existing
      : this.intents.prepare(scope, 'gst-return-file', targetId, payload);

    const mutation = this.shopContext.beginMutation();
    return this.intents
      .send<FileIntentPayload, GstReturnPeriodDetailDto>(
        scope,
        intent,
        (frozenPayload, operationKey) => {
          const body: FileGstReturnRequest = {
            expectedHash: frozenPayload.expectedHash,
            arn: frozenPayload.arn,
            filedOn: frozenPayload.filedOn,
            operationKey,
          };
          return this.http.post<GstReturnPeriodDetailDto>(
            GST_RETURN_ENDPOINTS.file(frozenPayload.returnType, frozenPayload.period),
            body,
            { context: scopedRequestContext(scope) },
          );
        },
      )
      .pipe(finalize(() => mutation.release()));
  }

  private currentScope(): FinancialOperationScope | null {
    const scope = this.shopContext.scope();
    if (!scope?.userId || !scope?.shopId) {
      return null;
    }
    return { userId: scope.userId, shopId: scope.shopId };
  }
}
