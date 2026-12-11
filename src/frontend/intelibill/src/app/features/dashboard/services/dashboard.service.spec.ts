import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { environment } from '../../../../environments/environment';
import { DashboardService } from './dashboard.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('DashboardService', () => {
  let service: DashboardService;
  let httpMock: HttpTestingController;
  const apiUrl = `${environment.apiBaseUrl}/dashboard`;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(DashboardService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('getDashboard performs GET to /dashboard without query params', () => {
    const mockData = {
      generatedAt: '2026-06-09T10:30:00Z',
      startDate: '2026-06-01',
      endDate: '2026-06-09',
      salesCount: 42,
      hasNoSalesActivity: false,
      netSalesBooked: 14000,
      netProfit: 2000,
      netExpense: 1000,
      supplierPayables: 2750,
      lowStockItemCount: 2,
      alerts: [],
      salesTrendSeries: [],
    };

    service.getDashboard({}).subscribe((res) => expect(res).toEqual(mockData));

    const req = httpMock.expectOne(apiUrl);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.keys()).toEqual([]);
    req.flush(mockData);
  });

  it('getDashboard includes from date query param when provided', () => {
    const mockData = {
      generatedAt: '2026-06-09T10:30:00Z',
      startDate: '2026-05-01',
      endDate: '2026-06-09',
      salesCount: 150,
      hasNoSalesActivity: false,
      netSalesBooked: 46000,
      netProfit: 6400,
      netExpense: 3500,
      supplierPayables: 4800,
      lowStockItemCount: 4,
      alerts: [],
      salesTrendSeries: [],
    };

    service.getDashboard({ from: '2026-05-01' }).subscribe((res) => expect(res).toEqual(mockData));

    const req = httpMock.expectOne(`${apiUrl}?from=2026-05-01`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('from')).toBe('2026-05-01');
    req.flush(mockData);
  });

  it('getDashboard includes to date query param when provided', () => {
    const mockData = {
      generatedAt: '2026-06-09T10:30:00Z',
      startDate: '2026-06-01',
      endDate: '2026-06-30',
      salesCount: 60,
      hasNoSalesActivity: false,
      netSalesBooked: 20500,
      netProfit: 2800,
      netExpense: 1500,
      supplierPayables: 2250,
      lowStockItemCount: 1,
      alerts: [],
      salesTrendSeries: [],
    };

    service.getDashboard({ to: '2026-06-30' }).subscribe((res) => expect(res).toEqual(mockData));

    const req = httpMock.expectOne(`${apiUrl}?to=2026-06-30`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('to')).toBe('2026-06-30');
    req.flush(mockData);
  });

  it('getDashboard includes both from and to date query params', () => {
    const mockData = {
      generatedAt: '2026-06-15T14:20:00Z',
      startDate: '2026-05-15',
      endDate: '2026-06-15',
      salesCount: 95,
      hasNoSalesActivity: false,
      netSalesBooked: 32500,
      netProfit: 4160,
      netExpense: 2200,
      supplierPayables: 3900,
      lowStockItemCount: 1,
      alerts: [],
      salesTrendSeries: [],
    };

    service.getDashboard({ from: '2026-05-15', to: '2026-06-15' }).subscribe((res) => expect(res).toEqual(mockData));

    const req = httpMock.expectOne(`${apiUrl}?from=2026-05-15&to=2026-06-15`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('from')).toBe('2026-05-15');
    expect(req.request.params.get('to')).toBe('2026-06-15');
    req.flush(mockData);
  });
});
