import { TestBed } from '@angular/core/testing';
import { IbPeriodPickerComponent, type IbPeriodPickerMode } from '@intelibill/ui';
import { describe, expect, it, vi } from 'vitest';

const FISCAL_MONTH_LABELS = [
  'Apr',
  'May',
  'Jun',
  'Jul',
  'Aug',
  'Sep',
  'Oct',
  'Nov',
  'Dec',
  'Jan',
  'Feb',
  'Mar',
] as const;

const FISCAL_QUARTER_LABELS = [
  'Q1 2026–27',
  'Q2 2026–27',
  'Q3 2026–27',
  'Q4 2026–27',
] as const;

interface SetupOptions {
  mode?: IbPeriodPickerMode;
  value?: string | null;
  min?: string | null;
  max?: string | null;
  fiscalYearStartMonth?: number;
  fiscalYear?: number;
  yearLabel?: string;
  monthLabels?: readonly string[];
  quarterLabels?: readonly string[];
  previousYearLabel?: string;
  nextYearLabel?: string;
  ariaLabel?: string;
}

async function setup(options: SetupOptions = {}) {
  const fixture = TestBed.createComponent(IbPeriodPickerComponent);
  const valueChanges = vi.fn();
  const yearChanges = vi.fn();

  fixture.componentRef.setInput('mode', options.mode ?? 'month');
  fixture.componentRef.setInput('value', options.value ?? null);
  fixture.componentRef.setInput('min', options.min ?? null);
  fixture.componentRef.setInput('max', options.max ?? null);
  fixture.componentRef.setInput('fiscalYearStartMonth', options.fiscalYearStartMonth ?? 4);
  fixture.componentRef.setInput('fiscalYear', options.fiscalYear ?? 2026);
  fixture.componentRef.setInput('yearLabel', options.yearLabel ?? '2026–27');
  fixture.componentRef.setInput('monthLabels', options.monthLabels ?? FISCAL_MONTH_LABELS);
  fixture.componentRef.setInput('quarterLabels', options.quarterLabels ?? FISCAL_QUARTER_LABELS);
  fixture.componentRef.setInput('previousYearLabel', options.previousYearLabel ?? 'Previous year');
  fixture.componentRef.setInput('nextYearLabel', options.nextYearLabel ?? 'Next year');
  fixture.componentRef.setInput('ariaLabel', options.ariaLabel ?? 'Return period');

  fixture.componentInstance.valueChange.subscribe(valueChanges);
  fixture.componentInstance.yearChange.subscribe(yearChanges);

  fixture.detectChanges();
  await fixture.whenStable();

  const host: HTMLElement = fixture.nativeElement;
  const cells = () => [...host.querySelectorAll<HTMLButtonElement>('button.ib-period-picker__cell')];
  const prevButton = () => host.querySelector<HTMLButtonElement>('button[aria-label="Previous year"]');
  const nextButton = () => host.querySelector<HTMLButtonElement>('button[aria-label="Next year"]');

  return { fixture, host, cells, prevButton, nextButton, valueChanges, yearChanges };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('Period picker', () => {
  it('aligns months to the April-to-March fiscal year by default', async () => {
    const { host, cells, valueChanges } = await setup({
      value: '2027-01',
    });

    const buttons = cells();
    expect(buttons.map((button) => button.dataset['period'])).toEqual([
      '2026-04',
      '2026-05',
      '2026-06',
      '2026-07',
      '2026-08',
      '2026-09',
      '2026-10',
      '2026-11',
      '2026-12',
      '2027-01',
      '2027-02',
      '2027-03',
    ]);
    expect(buttons.map((button) => button.textContent?.trim())).toEqual([...FISCAL_MONTH_LABELS]);
    expect(host.querySelector('.ib-period-picker__year')?.textContent?.trim()).toBe('2026–27');
    expect(host.querySelector('[role="group"]')?.getAttribute('aria-label')).toBe('Return period');
    expect(buttons[9]?.getAttribute('aria-pressed')).toBe('true');
    expect(buttons[0]?.getAttribute('aria-pressed')).toBe('false');

    buttons[0]?.click();
    expect(valueChanges).toHaveBeenCalledExactlyOnceWith('2026-04');

    valueChanges.mockClear();
    buttons[9]?.click();
    expect(valueChanges).not.toHaveBeenCalled();
  });

  it('supports a custom fiscal year start month', async () => {
    const { cells } = await setup({
      fiscalYearStartMonth: 1,
      fiscalYear: 2026,
      yearLabel: '2026',
    });

    const periods = cells().map((button) => button.dataset['period']);
    expect(periods[0]).toBe('2026-01');
    expect(periods[11]).toBe('2026-12');
  });

  it('maps fiscal quarters to Apr-Jun = Q1, Jul-Sep = Q2, Oct-Dec = Q3, and Jan-Mar = Q4', async () => {
    const { fixture, cells, valueChanges } = await setup({
      mode: 'quarter',
      value: '2026-04',
    });

    const buttons = cells();
    expect(buttons.map((button) => button.dataset['period'])).toEqual([
      '2026-04',
      '2026-07',
      '2026-10',
      '2027-01',
    ]);
    expect(buttons.map((button) => button.textContent?.trim())).toEqual([...FISCAL_QUARTER_LABELS]);
    expect(buttons[0]?.getAttribute('aria-pressed')).toBe('true');

    // Mid-quarter month values still highlight their containing fiscal quarter.
    fixture.componentRef.setInput('value', '2026-06');
    fixture.detectChanges();
    expect(cells()[0]?.getAttribute('aria-pressed')).toBe('true');

    fixture.componentRef.setInput('value', '2026-09');
    fixture.detectChanges();
    expect(cells()[1]?.getAttribute('aria-pressed')).toBe('true');

    fixture.componentRef.setInput('value', '2026-12');
    fixture.detectChanges();
    expect(cells()[2]?.getAttribute('aria-pressed')).toBe('true');

    fixture.componentRef.setInput('value', '2027-03');
    fixture.detectChanges();
    expect(cells()[3]?.getAttribute('aria-pressed')).toBe('true');

    // Clicking Q4 while value is 2027-03 emits the aligned first month of Q4.
    cells()[3]?.click();
    expect(valueChanges).toHaveBeenCalledExactlyOnceWith('2027-01');
  });

  it('disables months and year steppers outside min and max bounds', async () => {
    const { cells, prevButton, nextButton, valueChanges, yearChanges } = await setup({
      mode: 'month',
      fiscalYear: 2026,
      min: '2026-06',
      max: '2027-01',
    });

    const buttons = cells();
    // Apr (0) and May (1) are before min; Feb (10) and Mar (11) are after max.
    expect(buttons[0]?.disabled).toBe(true);
    expect(buttons[1]?.disabled).toBe(true);
    expect(buttons[2]?.disabled).toBe(false);
    expect(buttons[9]?.disabled).toBe(false);
    expect(buttons[10]?.disabled).toBe(true);
    expect(buttons[11]?.disabled).toBe(true);

    expect(prevButton()?.disabled).toBe(true);
    expect(nextButton()?.disabled).toBe(true);

    buttons[0]?.click();
    prevButton()?.click();
    nextButton()?.click();
    expect(valueChanges).not.toHaveBeenCalled();
    expect(yearChanges).not.toHaveBeenCalled();
  });

  it('enables year steppers when adjacent fiscal years contain selectable periods', async () => {
    const { prevButton, nextButton, yearChanges } = await setup({
      mode: 'month',
      fiscalYear: 2026,
      min: '2026-03',
      max: '2027-04',
    });

    expect(prevButton()?.disabled).toBe(false);
    expect(nextButton()?.disabled).toBe(false);

    prevButton()?.click();
    nextButton()?.click();
    expect(yearChanges).toHaveBeenNthCalledWith(1, 2025);
    expect(yearChanges).toHaveBeenNthCalledWith(2, 2027);
  });

  it('applies min and max bounds to quarters and year steppers in quarter mode', async () => {
    const { cells, prevButton, nextButton } = await setup({
      mode: 'quarter',
      fiscalYear: 2026,
      min: '2026-07',
      max: '2026-10',
    });

    const buttons = cells();
    expect(buttons.map((button) => button.disabled)).toEqual([true, false, false, true]);
    expect(prevButton()?.disabled).toBe(true);
    expect(nextButton()?.disabled).toBe(true);
  });

  it('moves focus within the month grid using arrow, Home, and End keys while skipping disabled cells', async () => {
    const { fixture, cells } = await setup({
      mode: 'month',
      fiscalYear: 2026,
      value: '2026-05',
      min: '2026-05',
      max: '2027-02',
    });

    const buttons = cells();
    // Selected enabled cell May (index 1) has roving tabindex 0.
    expect(buttons[1]?.tabIndex).toBe(0);
    expect(buttons[2]?.tabIndex).toBe(-1);

    buttons[1]?.focus();
    buttons[1]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[2]);
    expect(buttons[2]?.tabIndex).toBe(0);

    // ArrowDown moves down one row in the 3-column month grid (Jun -> Sep, index 2 -> 5).
    buttons[2]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[5]);

    // ArrowUp moves up one row (Sep -> Jun, index 5 -> 2).
    buttons[5]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[2]);

    // ArrowLeft moves back to May (index 1); another ArrowLeft does not enter disabled Apr (index 0).
    buttons[2]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[1]);

    buttons[1]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[1]);

    // End jumps to last enabled month (Feb, index 10) and Home jumps to first enabled month (May, index 1).
    buttons[1]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[10]);

    buttons[10]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Home', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[1]);
  });

  it('moves focus across rows and columns in the quarter grid with arrow keys', async () => {
    const { fixture, cells } = await setup({
      mode: 'quarter',
      fiscalYear: 2026,
      value: '2026-04',
    });

    const buttons = cells();
    buttons[0]?.focus();

    buttons[0]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[2]);

    buttons[2]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[3]);

    buttons[3]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true }));
    fixture.detectChanges();
    expect(document.activeElement).toBe(buttons[1]);
  });
});
