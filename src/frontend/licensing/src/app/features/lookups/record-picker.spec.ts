import { TestBed } from '@angular/core/testing';
import { IbRecordPickerComponent, type IbRecordChoicePage } from '@intelibill/ui';
import { of, Subject } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';

describe('record selection', () => {
  it('browses without typing, pages duplicate names and emits the chosen record', async () => {
    const page = new Subject<IbRecordChoicePage>();
    const next = new Subject<IbRecordChoicePage>();
    const load = vi.fn().mockReturnValueOnce(page).mockReturnValueOnce(next);
    const fixture = TestBed.createComponent(IbRecordPickerComponent);
    fixture.componentRef.setInput('labels', {
      choose: 'Pick an account', filter: 'Filter', more: 'More', empty: 'No matches', retry: 'Retry', clear: 'Clear',
    });
    fixture.componentRef.setInput('load', load);
    fixture.componentRef.setInput('scope', 'session-one');
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const click = (label: string) => {
      const button = [...root.querySelectorAll('button')].find(item => item.textContent.trim() === label);
      expect(button).toBeDefined();
      button!.click();
      fixture.detectChanges();
    };
    const picked = vi.fn();
    fixture.componentInstance.picked.subscribe(picked);
    click('Pick an account');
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
    expect(root.querySelector('button')?.getAttribute('aria-expanded')).toBe('false');
  });

  it('forgets pending choices on an authority change', async () => {
    const delayed = new Subject<IbRecordChoicePage>();
    const fixture = TestBed.createComponent(IbRecordPickerComponent);
    fixture.componentRef.setInput('labels', {
      choose: 'Pick', filter: 'Filter', more: 'More', empty: 'Empty', retry: 'Retry', clear: 'Clear',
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
    expect(fixture.nativeElement.textContent).not.toContain('Previous tenant');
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
    fixture.componentRef.setInput('labels', { choose: 'Pick', filter: 'Filter', more: 'More', empty: 'Empty', retry: 'Retry', clear: 'Clear' });
    fixture.detectChanges();
    root.querySelector('button')!.click();
    await fixture.whenStable();
    fixture.detectChanges();
    const search = root.querySelector('input')!;
    search.value = 'City';
    search.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
    [...root.querySelectorAll('button')].find(node => node.textContent.trim() === 'More')!.click();
    await fixture.whenStable();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('[data-record-id="east"]')!.focus();
    updated = true;
    fixture.componentRef.setInput('refreshVersion', 1);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(search.value).toBe('City');
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(root.querySelector('[data-record-id="east"]')?.textContent.trim()).toBe('New East');
    });
    expect(document.activeElement?.getAttribute('data-record-id')).toBe('east');
    expect(load.mock.calls.slice(-2)).toEqual([['City', null], ['City', 'second']]);
  });

});
