import { Component, DestroyRef, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { describe, expect, it } from 'vitest';

import { InputValidators } from '../forms/input-validation';
import { GstClassificationFieldsComponent } from './gst-classification-fields.component';
import {
  bindGstClassificationControls,
  gstClassificationValidator,
} from './gst-classification-form';
import type { GstSupplyClass } from './gst-supply-class';

@Component({
  standalone: true,
  imports: [ReactiveFormsModule, GstClassificationFieldsComponent],
  template: `
    <form [formGroup]="form">
      <app-gst-classification-fields
        [formGroup]="form"
        idPrefix="test-item"
        taxRateControlName="defaultTaxRatePercent"
        [isRegularShop]="isRegularShop()"
        [minHsnDigits]="minHsnDigits()"
      />
    </form>
  `,
})
class HostComponent {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  readonly isRegularShop = signal(true);
  readonly minHsnDigits = signal(6);

  readonly form = this.fb.nonNullable.group(
    {
      supplyClass: ['Taxable' as GstSupplyClass],
      hsnCode: ['', InputValidators.hsnSacCode()],
      defaultTaxRatePercent: [0, InputValidators.percentage()],
    },
    {
      validators: gstClassificationValidator(this.isRegularShop, 'defaultTaxRatePercent'),
    },
  );

  constructor() {
    bindGstClassificationControls({
      form: this.form,
      supplyClass: this.form.controls.supplyClass,
      taxRate: this.form.controls.defaultTaxRatePercent,
      hsnCode: this.form.controls.hsnCode,
      isRegularShop: this.isRegularShop,
      destroyRef: this.destroyRef,
    });
  }
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('GstClassificationFieldsComponent', () => {
  function setup() {
    TestBed.configureTestingModule({
      imports: [
        HostComponent,
        TranslocoTestingModule.forRoot({
          langs: {
            'en-IN': {
              gst: {
                supplyClass: {
                  label: 'GST supply class',
                  hint: 'Class hint',
                  taxable: 'Taxable',
                  nilRated: 'Nil-rated (0% GST)',
                  exempt: 'Exempt',
                  nonGst: 'Non-GST',
                  requiresZeroRate: 'Non-taxable supplies must have a 0% rate.',
                },
                hsn: {
                  requiredForRegular: 'HSN required for regular shop',
                  minimumDigits: 'Enter at least {{digits}} digits.',
                },
              },
              errors: {
                invoice: { supplyClassRequired: 'Pick Nil-rated, Exempt, or Non-GST for 0%.' },
                item: { hsnCodeInvalid: 'HSN must be 4, 6 or 8 digits.' },
              },
            },
          },
          translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
          preloadLangs: true,
        }),
      ],
    });
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    return { fixture, host: fixture.componentInstance };
  }

  it('locks tax rate to zero and disables the control for non-taxable classes', () => {
    const { fixture, host } = setup();
    host.form.controls.defaultTaxRatePercent.setValue(18);
    host.form.controls.supplyClass.setValue('Exempt');
    fixture.detectChanges();

    expect(host.form.controls.defaultTaxRatePercent.value).toBe(0);
    expect(host.form.controls.defaultTaxRatePercent.disabled).toBe(true);

    host.form.controls.supplyClass.setValue('Taxable');
    fixture.detectChanges();
    expect(host.form.controls.defaultTaxRatePercent.enabled).toBe(true);
  });

  it('requires non-taxable supply class when a regular shop item has 0% rate', () => {
    const { fixture, host } = setup();
    host.form.controls.hsnCode.setValue('847130');
    host.form.markAllAsTouched();
    fixture.detectChanges();

    expect(host.form.hasError('supplyClassRequired')).toBe(true);
    const errorEl = fixture.nativeElement.querySelector('#test-item-supply-class-error');
    expect(errorEl?.textContent).toContain('Pick Nil-rated, Exempt, or Non-GST for 0%.');
  });

  it('refuses a GST rate on a non-taxable supply class and explains why', () => {
    const { fixture, host } = setup();
    host.form.controls.hsnCode.setValue('847130');
    host.form.controls.supplyClass.setValue('Exempt');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#test-item-supply-class-rate-error')).toBeNull();

    host.form.controls.defaultTaxRatePercent.setValue(18);
    fixture.detectChanges();

    expect(host.form.hasError('supplyClassRequiresZeroRate')).toBe(true);
    const errorEl = fixture.nativeElement.querySelector('#test-item-supply-class-rate-error');
    expect(errorEl?.textContent).toContain('Non-taxable supplies must have a 0% rate.');
  });

  it('requires HSN for regular shop except on NonGst and shows minimum-digits hint', () => {
    const { fixture, host } = setup();
    host.form.controls.defaultTaxRatePercent.setValue(18);
    host.form.markAllAsTouched();
    fixture.detectChanges();

    expect(host.form.hasError('hsnRequiredForRegular')).toBe(true);
    expect(fixture.nativeElement.querySelector('#test-item-hsn-hint')?.textContent).toContain('6');

    host.form.controls.supplyClass.setValue('NonGst');
    fixture.detectChanges();

    expect(host.form.valid).toBe(true);
    expect(fixture.nativeElement.querySelector('#test-item-hsn-hint')).toBeNull();
  });

  it('rejects 5-digit and 7-digit HSN codes', () => {
    const { host } = setup();
    host.form.controls.defaultTaxRatePercent.setValue(18);

    host.form.controls.hsnCode.setValue('84713');
    expect(host.form.controls.hsnCode.invalid).toBe(true);

    host.form.controls.hsnCode.setValue('8471301');
    expect(host.form.controls.hsnCode.invalid).toBe(true);

    host.form.controls.hsnCode.setValue('847130');
    expect(host.form.valid).toBe(true);
  });

  it('renders supply class after HSN and tax rate fields', () => {
    const { fixture } = setup();
    const controls = Array.from(
      fixture.nativeElement.querySelectorAll('input, select') as NodeListOf<HTMLElement>,
    ).map((el) => el.id);

    expect(controls).toEqual([
      'test-item-hsn',
      'test-item-tax',
      'test-item-supply-class',
    ]);
  });
});
