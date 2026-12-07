import { FormControl } from '@angular/forms';
import { describe, expect, it } from 'vitest';

import type { GstSupplyClass } from '../../../../shared/gst/gst-supply-class';
import {
  fillFromPickedHsnSuggestion,
  fillUntouchedFromHsnSuggestion,
} from './hsn-suggestion-form';

describe('hsn-suggestion-form (Option A)', () => {
  it('keeps Taxable and marks supply class touched when auto-fill receives a 0% suggestion', () => {
    const hsn = new FormControl('', { nonNullable: true });
    const rate = new FormControl(18, { nonNullable: true });
    const supplyClass = new FormControl<GstSupplyClass>('Taxable', { nonNullable: true });

    fillUntouchedFromHsnSuggestion({ hsnCode: '0401', gstRate: 0 }, hsn, rate, supplyClass);

    expect(hsn.value).toBe('0401');
    expect(rate.value).toBe(0);
    expect(supplyClass.value).toBe('Taxable');
    expect(supplyClass.touched).toBe(true);
  });

  it('leaves the rate alone when auto-fill meets a non-taxable class the user chose', () => {
    const hsn = new FormControl('', { nonNullable: true });
    const rate = new FormControl(0, { nonNullable: true });
    const supplyClass = new FormControl<GstSupplyClass>('Exempt', { nonNullable: true });
    supplyClass.markAsDirty();

    fillUntouchedFromHsnSuggestion({ hsnCode: '10063020', gstRate: 18 }, hsn, rate, supplyClass);

    expect(hsn.value).toBe('10063020');
    expect(supplyClass.value).toBe('Exempt');
    expect(rate.value).toBe(0);
  });

  it('switches an untouched non-taxable class to Taxable when auto-fill finds a positive rate', () => {
    const hsn = new FormControl('', { nonNullable: true });
    const rate = new FormControl(0, { nonNullable: true });
    const supplyClass = new FormControl<GstSupplyClass>('NilRated', { nonNullable: true });

    fillUntouchedFromHsnSuggestion({ hsnCode: '10063020', gstRate: 5 }, hsn, rate, supplyClass);

    expect(supplyClass.value).toBe('Taxable');
    expect(rate.value).toBe(5);
  });

  it('switches a non-taxable supply class back to Taxable when user picks a positive-rate suggestion', () => {
    const hsn = new FormControl('10063020', { nonNullable: true });
    const rate = new FormControl(0, { nonNullable: true });
    const supplyClass = new FormControl<GstSupplyClass>('Exempt', { nonNullable: true });

    fillFromPickedHsnSuggestion({ hsnCode: '10063020', gstRate: 5 }, hsn, rate, supplyClass);

    expect(hsn.value).toBe('10063020');
    expect(supplyClass.value).toBe('Taxable');
    expect(rate.value).toBe(5);
  });

  it('keeps Taxable and marks supply class touched when user picks a 0% suggestion', () => {
    const hsn = new FormControl('', { nonNullable: true });
    const rate = new FormControl(5, { nonNullable: true });
    const supplyClass = new FormControl<GstSupplyClass>('Taxable', { nonNullable: true });

    fillFromPickedHsnSuggestion({ hsnCode: '10063020', gstRate: 0 }, hsn, rate, supplyClass);

    expect(hsn.value).toBe('10063020');
    expect(rate.value).toBe(0);
    expect(supplyClass.value).toBe('Taxable');
    expect(supplyClass.touched).toBe(true);
  });
});
