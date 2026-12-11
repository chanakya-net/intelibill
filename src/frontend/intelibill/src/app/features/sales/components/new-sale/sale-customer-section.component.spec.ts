import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { describe, expect, it, vi } from 'vitest';

import { FormControl } from '@angular/forms';
import type { CustomerDto } from './sale-customer-section.component';
import { SaleCustomerSectionComponent } from './sale-customer-section.component';
import { requiredValue } from '../../../../../../tests/helpers/required-value';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SaleCustomerSectionComponent', () => {
  const customer: CustomerDto = {
    customerId: 'cust-1',
    name: 'Alice',
    phoneNumber: '+911234567890',
    address: null,
  };

  it('emits full customer on suggestion selection', () => {
    TestBed.configureTestingModule({
      imports: [SaleCustomerSectionComponent, TranslocoTestingModule.forRoot({ langs: { en: {} }, preloadLangs: true })],
    });

    const fixture = TestBed.createComponent(SaleCustomerSectionComponent);
    const component = fixture.componentInstance;
    const selectionSpy = vi.fn();

    component.customerSelected.subscribe(selectionSpy);
    component.customerNameControl = new FormControl('', { nonNullable: true });
    component.customerPhoneControl = new FormControl('', { nonNullable: true });
    component.customers = [customer];

    component.onCustomerSelect(customer.name);

    expect(selectionSpy).toHaveBeenCalledWith(customer);
  });

  it('emits search query changes', () => {
    TestBed.configureTestingModule({
      imports: [SaleCustomerSectionComponent, TranslocoTestingModule.forRoot({ langs: { en: {} }, preloadLangs: true })],
    });

    const fixture = TestBed.createComponent(SaleCustomerSectionComponent);
    const component = fixture.componentInstance;
    const searchSpy = vi.fn();
    component.customerNameControl = new FormControl('', { nonNullable: true });
    component.customerPhoneControl = new FormControl('', { nonNullable: true });

    component.searchCustomers.subscribe(searchSpy);

    component.onCustomerNameSearch({ query: 'ali' });

    expect(searchSpy).toHaveBeenCalledWith('ali');
  });

  it('supports keyboard ArrowDown and Enter selection with ARIA combobox attributes', () => {
    TestBed.configureTestingModule({
      imports: [SaleCustomerSectionComponent, TranslocoTestingModule.forRoot({ langs: { en: {} }, preloadLangs: true })],
    });

    const fixture = TestBed.createComponent(SaleCustomerSectionComponent);
    const component = fixture.componentInstance;
    const selectionSpy = vi.fn();
    component.customerSelected.subscribe(selectionSpy);
    component.customerNameControl = new FormControl('', { nonNullable: true });
    component.customerPhoneControl = new FormControl('', { nonNullable: true });
    component.customers = [customer];
    component.customerNameSuggestions = ['Alice · +911234567890 · cust-1'];
    fixture.detectChanges();

    const input = fixture.nativeElement.querySelector('input[role="combobox"]') as HTMLInputElement;
    expect(input.getAttribute('aria-expanded')).toBe('false');
    const popupId = input.getAttribute('aria-controls');
    expect(popupId).toBeTruthy();

    input.value = 'Ali';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
    expect(input.getAttribute('aria-expanded')).toBe('true');
    expect(fixture.nativeElement.querySelector(`[id="${popupId}"] [role="option"]`)).toBeTruthy();

    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
    fixture.detectChanges();
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    fixture.detectChanges();

    expect(selectionSpy).toHaveBeenCalledWith(customer);
    expect(input.value).toBe('Alice');
    expect(input.getAttribute('aria-expanded')).toBe('false');
    expect(fixture.nativeElement.querySelector(`[id="${popupId}"]`)).toBeNull();
  });

  it('emits null when suggestion does not resolve', () => {
    TestBed.configureTestingModule({
      imports: [SaleCustomerSectionComponent, TranslocoTestingModule.forRoot({ langs: { en: {} }, preloadLangs: true })],
    });

    const fixture = TestBed.createComponent(SaleCustomerSectionComponent);
    const component = fixture.componentInstance;
    const selectionSpy = vi.fn();
    component.customerSelected.subscribe(selectionSpy);
    component.customerNameControl = new FormControl('', { nonNullable: true });
    component.customerPhoneControl = new FormControl('', { nonNullable: true });
    component.customers = [customer];

    component.onCustomerSelect('Bob');

    expect(selectionSpy).toHaveBeenCalledWith(null);
  });

  it('does not emit stale selected customer when suggestion selected', () => {
    TestBed.configureTestingModule({
      imports: [SaleCustomerSectionComponent, TranslocoTestingModule.forRoot({ langs: { en: {} }, preloadLangs: true })],
    });

    const fixture = TestBed.createComponent(SaleCustomerSectionComponent);
    const component = fixture.componentInstance;
    const selectedSpy = vi.fn();
    component.selectedCustomer = customer;
    component.customerNameControl = new FormControl('', { nonNullable: true });
    component.customerPhoneControl = new FormControl('', { nonNullable: true });
    component.customerSelected.subscribe(selectedSpy);
    component.customers = [customer];

    component.onCustomerSelect(customer.name);

    expect(selectedSpy).toHaveBeenCalledWith(customer);
  });

  it('shows invalid phone validation message', () => {
    TestBed.configureTestingModule({
      imports: [SaleCustomerSectionComponent, TranslocoTestingModule.forRoot({ langs: { en: {} }, preloadLangs: true })],
    });

    const fixture = TestBed.createComponent(SaleCustomerSectionComponent);
    const component = fixture.componentInstance;
    component.customerNameControl = new FormControl('', { nonNullable: true });
    component.customerPhoneControl = new FormControl('abc', {
      nonNullable: true,
      validators: [() => ({ pattern: true })],
    });
    component.customerPhoneControl.markAsTouched();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('sales.newSale.invalidPhone');
    const root = fixture.nativeElement as HTMLElement;
    const phone = requiredValue(root.querySelector<HTMLInputElement>('input[type="tel"]'));
    const name = requiredValue(root.querySelector<HTMLInputElement>('input[role="combobox"]'));
    expect(root.querySelector(`label[for="${name.id}"]`)).toBeTruthy();
    expect(root.querySelector(`label[for="${phone.id}"]`)).toBeTruthy();
    expect(phone.getAttribute('aria-invalid')).toBe('true');
    expect(root.querySelector(`#${phone.getAttribute('aria-describedby')}`)?.textContent).toContain('invalidPhone');
  });
});
