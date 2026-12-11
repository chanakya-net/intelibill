import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

import { GST_RETURN_ENDPOINTS } from '../../../core/auth/auth.constants';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type {
  GstReturnPeriodDetailDto,
  GstReturnPeriodsOverviewDto,
} from './gst-returns.models';
import { GstReturnsService } from './gst-returns.service';

const SAMPLE_HASH = 'a'.repeat(64);
const SAMPLE_ARN = 'AA2911261234567';

class MemoryStorage {
  private readonly store = new Map<string, string>();
  getItem(key: string): string | null {
    return this.store.get(key) ?? null;
  }
  setItem(key: string, value: string): void {
    this.store.set(key, value);
  }
  removeItem(key: string): void {
    this.store.delete(key);
  }
  clear(): void {
    this.store.clear();
  }
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('GstReturnsService', () => {
  let service: GstReturnsService;
  let httpMock: HttpTestingController;
  let storage: MemoryStorage;
  let originalLocalStorage: PropertyDescriptor | undefined;

  function createSut() {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const context = TestBed.inject(ShopContextService);
    context.initialize({ userId: 'user-1', shopId: 'shop-1' });
    service = TestBed.inject(GstReturnsService);
    httpMock = TestBed.inject(HttpTestingController);
  }

  beforeEach(() => {
    originalLocalStorage = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
    storage = new MemoryStorage();
    Object.defineProperty(globalThis, 'localStorage', { configurable: true, value: storage });
    createSut();
  });

  afterEach(() => {
    httpMock.verify();
    if (originalLocalStorage) {
      Object.defineProperty(globalThis, 'localStorage', originalLocalStorage);
    }
    TestBed.resetTestingModule();
  });

  it('requests GST return periods for a fiscal year', async () => {
    const overview: GstReturnPeriodsOverviewDto = {
      fiscalYear: 2026,
      applicable: true,
      taxRegime: 'Regular',
      gstin: '29ABCDE1234F1Z5',
      filingFrequency: 'Monthly',
      periods: [],
    };

    const promise = firstValueFrom(service.getPeriods(2026));
    const req = httpMock.expectOne(`${GST_RETURN_ENDPOINTS.periods}?fiscalYear=2026`);
    expect(req.request.method).toBe('GET');
    req.flush(overview);

    await expect(promise).resolves.toEqual(overview);
  });

  it('requests detail for a return period', async () => {
    const detail: GstReturnPeriodDetailDto = {
      gstin: '29ABCDE1234F1Z5',
      returnType: 'Gstr1',
      periodKind: 'Month',
      period: '2026-10',
      periodStart: '2026-10-01',
      periodEnd: '2026-10-31',
      status: 'Prepared',
      preparedAt: '2026-11-05T10:00:00Z',
      preparedHash: SAMPLE_HASH,
      filedAt: null,
      filedOn: null,
      arn: null,
      filedHash: null,
      carriedForwardCount: 0,
      events: [],
    };

    const promise = firstValueFrom(service.getPeriodDetail('gstr1', '2026-10'));
    const req = httpMock.expectOne(GST_RETURN_ENDPOINTS.detail('gstr1', '2026-10'));
    expect(req.request.method).toBe('GET');
    req.flush(detail);

    await expect(promise).resolves.toEqual(detail);
  });

  it('sends prepare request with generated operationKey and reuses it on retry after uncertain failure', async () => {
    const firstAttempt = firstValueFrom(service.prepareReturn('gstr1', '2026-10', SAMPLE_HASH));
    const req1 = httpMock.expectOne(GST_RETURN_ENDPOINTS.prepare('gstr1', '2026-10'));
    expect(req1.request.method).toBe('POST');
    expect(req1.request.body.expectedHash).toBe(SAMPLE_HASH);
    const firstKey = req1.request.body.operationKey as string;
    expect(firstKey).toMatch(/^gst-return-prepare-/);
    req1.flush('Unavailable', { status: 503, statusText: 'Service Unavailable' });
    await expect(firstAttempt).rejects.toBeDefined();

    const retryAttempt = firstValueFrom(service.prepareReturn('gstr1', '2026-10', SAMPLE_HASH));
    const req2 = httpMock.expectOne(GST_RETURN_ENDPOINTS.prepare('gstr1', '2026-10'));
    expect(req2.request.body.operationKey).toBe(firstKey);
    req2.flush({
      gstin: '29ABCDE1234F1Z5',
      returnType: 'Gstr1',
      periodKind: 'Month',
      period: '2026-10',
      periodStart: '2026-10-01',
      periodEnd: '2026-10-31',
      status: 'Prepared',
      preparedAt: '2026-11-05T10:00:00Z',
      preparedHash: SAMPLE_HASH,
      filedAt: null,
      filedOn: null,
      arn: null,
      filedHash: null,
      carriedForwardCount: 0,
      events: [],
    });

    const result = await retryAttempt;
    expect(result.status).toBe('Prepared');
  });

  it('uppercases ARN and includes operationKey when filing a return', async () => {
    const promise = firstValueFrom(
      service.fileReturn('gstr1', '2026-10', {
        expectedHash: SAMPLE_HASH,
        arn: ' aa2911261234567 ',
        filedOn: '2026-11-10',
      }),
    );

    const req = httpMock.expectOne(GST_RETURN_ENDPOINTS.file('gstr1', '2026-10'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body.arn).toBe(SAMPLE_ARN);
    expect(req.request.body.filedOn).toBe('2026-11-10');
    expect(req.request.body.expectedHash).toBe(SAMPLE_HASH);
    expect(req.request.body.operationKey).toMatch(/^gst-return-file-/);

    req.flush({
      gstin: '29ABCDE1234F1Z5',
      returnType: 'Gstr1',
      periodKind: 'Month',
      period: '2026-10',
      periodStart: '2026-10-01',
      periodEnd: '2026-10-31',
      status: 'Filed',
      preparedAt: '2026-11-05T10:00:00Z',
      preparedHash: SAMPLE_HASH,
      filedAt: '2026-11-10T09:00:00Z',
      filedOn: '2026-11-10',
      arn: SAMPLE_ARN,
      filedHash: SAMPLE_HASH,
      carriedForwardCount: 0,
      events: [],
    });

    const result = await promise;
    expect(result.status).toBe('Filed');
    expect(result.arn).toBe(SAMPLE_ARN);
  });
});
