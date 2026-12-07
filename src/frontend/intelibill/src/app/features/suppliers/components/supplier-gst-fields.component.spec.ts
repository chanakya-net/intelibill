import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { describe, expect, it } from 'vitest';
import { SupplierGstFieldsComponent } from './supplier-gst-fields.component';
import { createSupplierGstForm, supplierGstRequest } from './supplier-gst-form';

function createSut() {
  TestBed.configureTestingModule({
    imports: [SupplierGstFieldsComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
  });
  const fixture = TestBed.createComponent(SupplierGstFieldsComponent);
  const form = createSupplierGstForm();
  fixture.componentRef.setInput('form', form);
  fixture.detectChanges();
  return { component: fixture.componentInstance, form };
}

describe('Supplier GST fields', () => {
  it('requires a valid GSTIN and derives the state without replacing an explicit choice', () => {
    const { component, form } = createSut();
    form.controls.registrationType.setValue('Regular');
    expect(form.errors?.['supplierGst']).toBe('gstinRequired');

    const input = document.createElement('input');
    input.addEventListener('input', event => component.onGstinInput(event));
    input.value = '29abcde1234f1zw';
    form.controls.gstin.setValue(input.value);
    input.dispatchEvent(new Event('input'));
    expect(form.controls.stateCode.value).toBe('29');
    expect(form.valid).toBe(true);

    form.controls.stateCode.markAsDirty();
    form.controls.stateCode.setValue('27');
    input.dispatchEvent(new Event('input'));
    expect(form.controls.stateCode.value).toBe('27');
    expect(form.errors?.['supplierGst']).toBe('gstinStateMismatch');
  });

  it('clears GSTIN and PAN on switching to overseas and requires state when switching back', () => {
    const { component, form } = createSut();
    form.patchValue({ registrationType: 'Overseas', gstin: '29ABCDE1234F1ZW', pan: 'ABCDE1234F' });
    component.onRegistrationChange();
    expect(supplierGstRequest(form)).toMatchObject({ gstin: null, pan: null, stateCode: '96' });

    form.controls.registrationType.setValue('Unregistered');
    component.onRegistrationChange();
    expect(form.controls.stateCode.value).toBe('');
    expect(form.errors?.['supplierGst']).toBe('stateRequired');
  });
});
