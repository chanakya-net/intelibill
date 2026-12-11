import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';

import { type Observable, map } from 'rxjs';

import { SERVICE_ENDPOINTS } from '../../../core/auth/auth.constants';
import {
  normalizeServiceCatalogResponse,
  type AddServiceRequest,
  type Service,
  type ServiceCatalogResponse,
  type ServiceQuery,
  type UpdateServiceRequest,
} from './service.models';

@Injectable({ providedIn: 'root' })
export class ServiceService {
  private readonly http = inject(HttpClient);

  getServices(query: ServiceQuery): Observable<ServiceCatalogResponse> {
    let params = new HttpParams()
      .set('search', query.search)
      .set('includeInactive', query.includeInactive);
    if (query.gstGap) {
      params = params.set('gstGap', query.gstGap);
    }

    return this.http
      .get<ServiceCatalogResponse | readonly Service[]>(SERVICE_ENDPOINTS.list, { params })
      .pipe(map(normalizeServiceCatalogResponse));
  }

  addService(payload: AddServiceRequest): Observable<Service> {
    return this.http.post<Service>(SERVICE_ENDPOINTS.add, payload);
  }

  updateService(serviceId: string, payload: UpdateServiceRequest): Observable<void> {
    return this.http.patch<void>(SERVICE_ENDPOINTS.update(serviceId), payload);
  }

  activateService(serviceId: string): Observable<void> {
    return this.http.post<void>(SERVICE_ENDPOINTS.activate(serviceId), {});
  }

  deactivateService(serviceId: string): Observable<void> {
    return this.http.post<void>(SERVICE_ENDPOINTS.deactivate(serviceId), {});
  }
}
