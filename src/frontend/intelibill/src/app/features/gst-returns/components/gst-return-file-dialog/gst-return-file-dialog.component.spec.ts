import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { GstReturnFileDialogComponent } from './gst-return-file-dialog.component';

const enIN = JSON.parse(
  readFileSync(join(process.cwd(), 'public/assets/i18n/en-IN.json'), 'utf-8'),
) as Record<string, unknown>;

const SAMPLE_HASH = '1234567890abcdef'.repeat(4);

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('GstReturnFileDialogComponent', () => {
  beforeEach(() => {
    TestBed.resetTestingModule();
  });

  function createSut(overrides: {
    open?: boolean;
    preparedHash?: string | null;
    periodEnd?: string | null;
    submitting?: boolean;
    errorKey?: string;
  } = {}) {
    TestBed.configureTestingModule({
      imports: [
        GstReturnFileDialogComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': enIN },
          translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
        }),
      ],
    });
    const fixture = TestBed.createComponent(GstReturnFileDialogComponent);
    fixture.componentRef.setInput('open', overrides.open ?? true);
    fixture.componentRef.setInput('returnTypeLabel', 'GSTR-1');
    fixture.componentRef.setInput('periodLabel', 'Oct 2026');
    fixture.componentRef.setInput('preparedHash', overrides.preparedHash ?? SAMPLE_HASH);
    fixture.componentRef.setInput('periodEnd', overrides.periodEnd ?? '2026-10-31');
    fixture.componentRef.setInput('submitting', overrides.submitting ?? false);
    fixture.componentRef.setInput('errorKey', overrides.errorKey ?? '');
    fixture.detectChanges();
    return fixture;
  }

  it('displays the 12-char prepared hash prefix and validates ARN and filedOn date', () => {
    const fixture = createSut({ periodEnd: '2020-10-31' });
    const component = fixture.componentInstance;
    const confirmed = vi.fn();
    component.confirm.subscribe(confirmed);

    expect(component.hashPrefix()).toBe('1234567890ab');
    expect(component.canSubmit()).toBe(false);

    component.onArnInput('invalid');
    component.onSubmit();
    expect(component.showArnError()).toBe(true);
    expect(confirmed).not.toHaveBeenCalled();

    component.onArnInput('aa2910261234567');
    component.onFiledOnInput('2020-11-10');
    expect(component.arnValid()).toBe(true);
    expect(component.filedOnValid()).toBe(true);
    expect(component.canSubmit()).toBe(true);

    component.onSubmit();
    expect(confirmed).toHaveBeenCalledWith({
      arn: 'AA2910261234567',
      filedOn: '2020-11-10',
    });
  });

  it('accepts a filing date only after the period end, offering the next day as the earliest', () => {
    const fixture = createSut({ periodEnd: '2020-10-31' });
    const component = fixture.componentInstance;
    const input = document.getElementById('gst-file-date') as HTMLInputElement | null;

    expect(component.earliestFiledOn()).toBe('2020-11-01');
    expect(input?.min).toBe('2020-11-01');
    component.onFiledOnInput('2020-10-31');
    expect(component.filedOnValid()).toBe(false);
    component.onFiledOnInput('2020-11-01');
    expect(component.filedOnValid()).toBe(true);
  });

  it('rejects filed-on dates before periodEnd and emits cancelled on close', () => {
    const fixture = createSut({ periodEnd: '2020-10-31' });
    const component = fixture.componentInstance;
    const cancelled = vi.fn();
    component.cancelled.subscribe(cancelled);

    component.onArnInput('AA2910261234567');
    component.onFiledOnInput('2020-10-15');
    expect(component.filedOnValid()).toBe(false);
    expect(component.canSubmit()).toBe(false);

    component.onClose();
    expect(cancelled).toHaveBeenCalledTimes(1);
  });
});
