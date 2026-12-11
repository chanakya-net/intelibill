import {
  type PartyDirectoryQuery,
  type SupplierDirectoryPage,
  directoryParams,
} from '../../../shared/models/party-directory.models';
import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';

import type { Observable } from 'rxjs';

import { SUPPLIER_ENDPOINTS } from '../../../core/auth/auth.constants';

export type SupplierRegistrationType = 'Regular' | 'Composition' | 'Unregistered' | 'Overseas' | 'Sez';

interface SupplierGstProfile {
  readonly registrationType: SupplierRegistrationType;
  readonly gstin: string | null;
  readonly stateCode: string | null;
  readonly pan: string | null;
  readonly legalName: string | null;
}

export interface Supplier extends SupplierGstProfile {
  readonly supplierId: string;
  readonly name: string;
  readonly contactPersonName: string | null;
  readonly contactPersonPhone: string | null;
  readonly address: string;
  readonly city: string;
  readonly stateName: string | null;
  readonly pin: string;
  readonly isSystem: boolean;
  readonly isActive: boolean;
  readonly isPreferred: boolean;
  readonly balanceDue: number;
}

export interface EditSupplierRequest extends SupplierGstProfile {
  readonly name: string;
  readonly contactPersonName: string | null;
  readonly contactPersonPhone: string | null;
  readonly address: string;
  readonly city: string;
  readonly pin: string;
  readonly isActive: boolean;
  readonly isPreferred: boolean;
}

export interface AddSupplierRequest extends EditSupplierRequest {
  readonly gstLookupId?: string;
  readonly alsoAddAsCustomer?: boolean;
}

@Injectable({ providedIn: 'root' })
export class SupplierService {
  private readonly http = inject(HttpClient);

  getDirectory(query: PartyDirectoryQuery = {}): Observable<SupplierDirectoryPage> {
    return this.http.get<SupplierDirectoryPage>(SUPPLIER_ENDPOINTS.directory, {
      params: directoryParams(query, true),
    });
  }

  getSupplier(supplierId: string): Observable<Supplier> {
    return this.http.get<Supplier>(SUPPLIER_ENDPOINTS.update(encodeURIComponent(supplierId)));
  }

  getSuppliers(): Observable<readonly Supplier[]> {
    return this.http.get<readonly Supplier[]>(SUPPLIER_ENDPOINTS.list);
  }

  addSupplier(payload: AddSupplierRequest): Observable<Supplier> {
    return this.http.post<Supplier>(SUPPLIER_ENDPOINTS.add, payload);
  }

  editSupplier(supplierId: string, payload: EditSupplierRequest): Observable<Supplier> {
    return this.http.put<Supplier>(SUPPLIER_ENDPOINTS.update(supplierId), payload);
  }
}
