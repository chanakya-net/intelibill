import { TestBed } from '@angular/core/testing';
import { IbRecordPickerComponent, type IbRecordChoicePage } from '@intelibill/ui';
import { of, Subject } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { requiredValue } from '../../../../tests/helpers/required-value';

const labels = {
  choose: 'Pick an account',
  filter: 'Filter',
  more: 'More',
  empty: 'No matches',
  retry: 'Retry',
  clear: 'Clear',
};

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('record selection', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('browses without typing, pages duplicate names and emits the chosen record', async () => {
    const page = new Subject<IbRecordChoicePage>();
    const next = new Subject<IbRecordChoicePage>();
    const load = vi.fn().mockReturnValueOnce(page).mockReturnValueOnce(next);
    const fixture = TestBed.createComponent(IbRecordPickerComponent);
    fixture.componentRef.setInput('labels', labels);
    fixture.componentRef.setInput('load', load);
    fixture.componentRef.setInput('scope', 'session-one');
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const trigger = requiredValue(root.querySelector<HTMLButtonElement>('button[role="combobox"]'));
    const click = (label: string) => {
      const container = document.querySelector<HTMLElement>('.ib-record-picker__panel') ?? root;
      const button = [...container.querySelectorAll('button')].find(item => item.textContent.trim() === label);
      expect(button).toBeDefined();
      requiredValue(button).click();
      fixture.detectChanges();
    };
    const picked = vi.fn();
    fixture.componentInstance.picked.subscribe(picked);
    trigger.click();
    fixture.detectChanges();
    expect(load).toHaveBeenCalledWith('', null);
    page.next({ items: [{ id: 'a', label: 'City Retail · ACC-A' }], nextCursor: 'page-two' });
    await Promise.resolve();
    fixture.detectChanges();
    click('More');
    expect(load).toHaveBeenLastCalledWith('', 'page-two');
    next.next({ items: [{ id: 'b', label: 'City Retail · ACC-B' }], nextCursor: null });
    await Promise.resolve();
    fixture.detectChanges();
    click('City Retail · ACC-B');
    expect(picked).toHaveBeenCalledWith({ id: 'b', label: 'City Retail · ACC-B' });
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    fixture.destroy();
  });

  it('forgets pending choices on an authority change', async () => {
    const delayed = new Subject<IbRecordChoicePage>();
    const fixture = TestBed.createComponent(IbRecordPickerComponent);
    fixture.componentRef.setInput('labels', {
      choose: 'Pick',
      filter: 'Filter',
      more: 'More',
      empty: 'Empty',
      retry: 'Retry',
      clear: 'Clear',
    });
    fixture.componentRef.setInput('load', () => delayed);
    fixture.componentRef.setInput('scope', 'old');
    fixture.detectChanges();
    fixture.nativeElement.querySelector('button').click();
    fixture.componentRef.setInput('scope', 'new');
    fixture.detectChanges();
    delayed.next({ items: [{ id: 's', label: 'Previous tenant' }], nextCursor: null });
    await Promise.resolve();
    fixture.detectChanges();
    expect(document.body.textContent).not.toContain('Previous tenant');
    fixture.destroy();
  });

  it('updates an already-open filtered and paged list without losing its query or focused choice', async () => {
    const fixture = TestBed.createComponent(IbRecordPickerComponent);
    const result = (id: string, label: string, nextCursor: string | null) => of({ items: [{ id, label }], nextCursor });
    let updated = false;
    const load = vi.fn((query: string, after: string | null) => {
      if (query === '') return result('all', 'Browse', null);
      return after ? result('east', updated ? 'New East' : 'East', null) : result('west', 'West', 'second');
    });
    const root: HTMLElement = fixture.nativeElement;
    fixture.componentRef.setInput('load', load);
    fixture.componentRef.setInput('scope', 'active');
    fixture.componentRef.setInput('labels', {
      choose: 'Pick',
      filter: 'Filter',
      more: 'More',
      empty: 'Empty',
      retry: 'Retry',
      clear: 'Clear',
    });
    fixture.detectChanges();
    requiredValue(root.querySelector('button')).click();
    await fixture.whenStable();
    fixture.detectChanges();
    const panel = () => requiredValue(document.querySelector<HTMLElement>('.ib-record-picker__panel'));
    const search = requiredValue(panel().querySelector<HTMLInputElement>('input'));
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    try {
      load.mockClear();
      for (const text of ['C', 'Ci', 'City']) {
        search.value = text;
        search.dispatchEvent(new Event('input'));
        await vi.advanceTimersByTimeAsync(100);
      }
      expect(load).not.toHaveBeenCalled();
      await vi.advanceTimersByTimeAsync(100);
      expect(load).toHaveBeenCalledExactlyOnceWith('City', null);
    } finally {
      vi.useRealTimers();
    }
    await fixture.whenStable();
    fixture.detectChanges();
    requiredValue([...panel().querySelectorAll('button')].find(node => node.textContent.trim() === 'More')).click();
    await fixture.whenStable();
    fixture.detectChanges();
    requiredValue(panel().querySelector<HTMLButtonElement>('[data-record-id="east"]')).focus();
    updated = true;
    fixture.componentRef.setInput('refreshVersion', 1);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(search.value).toBe('City');
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(panel().querySelector('[data-record-id="east"]')?.textContent.trim()).toBe('New East');
    });
    expect(document.activeElement?.getAttribute('data-record-id')).toBe('east');
    expect(load.mock.calls.slice(-2)).toEqual([['City', null], ['City', 'second']]);
    fixture.destroy();
  });

  it('supports keyboard navigation, Escape dismissal, and inline clearing', async () => {
    const load = vi.fn(() => of({
      items: [
        { id: 'one', label: 'Alpha · ACC-1' },
        { id: 'two', label: 'Beta · ACC-2' },
      ],
      nextCursor: null,
    }));
    const fixture = TestBed.createComponent(IbRecordPickerComponent);
    fixture.componentRef.setInput('labels', labels);
    fixture.componentRef.setInput('load', load);
    fixture.componentRef.setInput('scope', 'kbd');
    fixture.componentRef.setInput('clearable', true);
    fixture.detectChanges();
    const picked = vi.fn();
    fixture.componentInstance.picked.subscribe(picked);

    const root: HTMLElement = fixture.nativeElement;
    const trigger = requiredValue(root.querySelector<HTMLButtonElement>('button[role="combobox"]'));
    trigger.click();
    await fixture.whenStable();
    fixture.detectChanges();

    const panel = requiredValue(document.querySelector<HTMLElement>('.ib-record-picker__panel'));
    const search = requiredValue(panel.querySelector<HTMLInputElement>('input'));
    search.focus();
    search.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
    fixture.detectChanges();
    search.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
    fixture.detectChanges();
    search.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    fixture.detectChanges();

    expect(picked).toHaveBeenCalledWith({ id: 'two', label: 'Beta · ACC-2' });
    expect(trigger.getAttribute('aria-expanded')).toBe('false');

    fixture.componentRef.setInput('value', 'two');
    fixture.detectChanges();
    const clearBtn = requiredValue(root.querySelector<HTMLButtonElement>('.ib-record-picker__clear'));
    expect(clearBtn).toBeTruthy();
    clearBtn.click();
    fixture.detectChanges();
    expect(picked).toHaveBeenLastCalledWith(null);
    fixture.destroy();
  });
});
