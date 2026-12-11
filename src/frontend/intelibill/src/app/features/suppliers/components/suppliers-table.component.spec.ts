import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { describe, expect, it } from 'vitest';

import { SuppliersTableComponent } from './suppliers-table.component';
import type { Supplier } from '../services/supplier.service';

describe('SuppliersTableComponent', () => {
  let fixture: ComponentFixture<SuppliersTableComponent>;
  let component: SuppliersTableComponent;

  const mockSuppliers: Supplier[] = [
    {
      supplierId: 's1',
      name: 'Acme',
      contactPersonName: 'Aman',
      contactPersonPhone: '1111111111',
      address: 'One Street',
      city: 'Delhi',
      stateCode: '07', registrationType: 'Unregistered', gstin: null, pan: null, legalName: null, stateName: 'Delhi',
      pin: '110001',
      isSystem: false,
      isActive: true,
      isPreferred: false,
      balanceDue: 0,
    },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SuppliersTableComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
    }).compileComponents();

    fixture = TestBed.createComponent(SuppliersTableComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('suppliers', mockSuppliers);
    component.canManageSuppliers = true;
  });

  it('renders with supplied rows', () => {
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;

    expect(host.textContent).toContain('Acme');
    expect(host.textContent).toContain('Delhi');
  });
});
