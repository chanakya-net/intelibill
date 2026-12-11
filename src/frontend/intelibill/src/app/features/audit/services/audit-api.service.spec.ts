import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

import { AUDIT_ENDPOINTS, USER_ENDPOINTS } from '../../../core/auth/auth.constants';
import { REQUEST_SCOPE } from '../../../core/context/scoped-request';
import type { ScopeOwner } from '../../../core/context/shop-scope';
import { AuditApiService } from './audit-api.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('AuditApiService', () => {
  const owner: ScopeOwner = { userId: 'user-owner', shopId: 'shop-1' };
  let service: AuditApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), AuditApiService],
    });
    service = TestBed.inject(AuditApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('sends GET /api/audit/events with populated query parameters and scope owner', () => {
    let responseBody: unknown;
    service
      .listEvents(owner, {
        from: '2026-12-01T00:00:00.000Z',
        to: '2026-12-08T23:59:59.999Z',
        action: 'Sale.Cancelled',
        entityType: 'Sale',
        entityId: 'sale-9',
        actorUserId: 'user-2',
        cursor: 'cur-1',
        limit: 25,
      })
      .subscribe((res) => (responseBody = res));

    const req = httpMock.expectOne((candidate) => candidate.url === AUDIT_ENDPOINTS.events);
    expect(req.request.method).toBe('GET');
    expect(req.request.context.get(REQUEST_SCOPE)).toEqual(owner);
    expect(req.request.params.get('from')).toBe('2026-12-01T00:00:00.000Z');
    expect(req.request.params.get('to')).toBe('2026-12-08T23:59:59.999Z');
    expect(req.request.params.get('action')).toBe('Sale.Cancelled');
    expect(req.request.params.get('entityType')).toBe('Sale');
    expect(req.request.params.get('entityId')).toBe('sale-9');
    expect(req.request.params.get('actorUserId')).toBe('user-2');
    expect(req.request.params.get('cursor')).toBe('cur-1');
    expect(req.request.params.get('limit')).toBe('25');

    req.flush({ items: [], nextCursor: null, searchWindowDays: 7 });
    expect(responseBody).toEqual({ items: [], nextCursor: null, searchWindowDays: 7 });
  });

  it('omits unset query parameters', () => {
    service.listEvents(owner, { limit: 50 }).subscribe();

    const req = httpMock.expectOne((candidate) => candidate.url === AUDIT_ENDPOINTS.events);
    expect(req.request.params.keys()).toEqual(['limit']);
    req.flush({ items: [], nextCursor: null, searchWindowDays: 7 });
  });

  it('loads shop actors with fallback display names', () => {
    let actors: unknown;
    service.listActors(owner).subscribe((result) => (actors = result));

    const req = httpMock.expectOne(USER_ENDPOINTS.list);
    expect(req.request.method).toBe('GET');
    expect(req.request.context.get(REQUEST_SCOPE)).toEqual(owner);
    req.flush([
      {
        userId: 'u-1',
        firstName: 'Asha',
        lastName: 'Rao',
        email: 'asha@shop.test',
        role: 'Owner',
      },
      {
        userId: 'u-2',
        firstName: '',
        lastName: '',
        email: 'manager@shop.test',
        role: 'Manager',
      },
      {
        userId: 'u-3',
        firstName: '',
        lastName: '',
        email: null,
        role: 'Staff',
      },
    ]);

    expect(actors).toEqual([
      { userId: 'u-1', displayName: 'Asha Rao', role: 'Owner' },
      { userId: 'u-2', displayName: 'manager@shop.test', role: 'Manager' },
      { userId: 'u-3', displayName: 'u-3', role: 'Staff' },
    ]);
  });
});
