import { Injectable, inject, signal } from '@angular/core';
import { ShopContextService } from '../context/shop-context.service';

export interface Gstr2bBookingPrefill {
  readonly caseId: string;
  readonly period: string;
  readonly supplierId: string;
  readonly supplierDocumentNumber: string;
  readonly supplierDocumentDate: string;
  readonly bookingDate: string;
  readonly documentType: 'Invoice' | 'CreditNote' | 'DebitNote';
  readonly placeOfSupplyStateCode: string | null;
  readonly reverseCharge: boolean;
  readonly documentTotal: number;
}

@Injectable({ providedIn: 'root' })
export class Gstr2bBookingHandoff {
  private readonly shop = inject(ShopContextService);
  private readonly current = signal<Gstr2bBookingPrefill | null>(null);
  private readonly result = signal<{ readonly caseId: string; readonly billId: string } | null>(null);
  readonly prefill = this.current.asReadonly();
  readonly booked = this.result.asReadonly();

  constructor() {
    this.shop.onDetach(() => {
      this.current.set(null);
      this.result.set(null);
    });
  }

  start(prefill: Gstr2bBookingPrefill): void {
    this.result.set(null);
    this.current.set(prefill);
  }

  finish(prefill: Gstr2bBookingPrefill, billId: string): boolean {
    if (this.current() !== prefill) return false;
    this.current.set(null);
    this.result.set({ caseId: prefill.caseId, billId });
    return true;
  }

  clearBooked(): void {
    this.result.set(null);
  }
}
