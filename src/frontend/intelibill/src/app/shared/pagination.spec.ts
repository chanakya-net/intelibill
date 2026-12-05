import { TestBed } from '@angular/core/testing';
import { IbPaginationComponent } from '@intelibill/ui';
import { describe, expect, it, vi } from 'vitest';

async function setup(total: number) {
  const fixture = TestBed.createComponent(IbPaginationComponent);
  const receivedSize = vi.fn();
  const receivedPage = vi.fn();
  fixture.componentRef.setInput('page', 1);
  fixture.componentRef.setInput('pageSize', 50);
  fixture.componentRef.setInput('total', total);
  fixture.componentRef.setInput('prevLabel', 'Previous');
  fixture.componentRef.setInput('nextLabel', 'Next');
  fixture.componentRef.setInput('pageSizeLabel', 'Rows per page');
  fixture.componentInstance.pageChange.subscribe(receivedPage);
  fixture.componentInstance.pageSizeChange.subscribe(receivedSize);
  fixture.detectChanges();
  await fixture.whenStable();

  const host: HTMLElement = fixture.nativeElement;
  return { host, receivedPage, receivedSize };
}

describe('Table pagination', () => {
  it('keeps the labeled rows-per-page control available when all rows fit on one page', async () => {
    const { host, receivedSize } = await setup(24);
    const select = host.querySelector('label select');
    expect(select).toBeInstanceOf(HTMLSelectElement);
    if (!(select instanceof HTMLSelectElement)) return;

    expect(select.labels?.item(0)?.textContent).toContain('Rows per page');
    expect(select.selectedOptions.item(0)?.textContent?.trim()).toBe('50');
    expect([...host.querySelectorAll('button')].every(button => button.disabled)).toBe(true);

    select.selectedIndex = 0;
    select.dispatchEvent(new Event('change', { bubbles: true }));
    expect(receivedSize).toHaveBeenCalledExactlyOnceWith(20);
  });

  it('keeps previous and next navigation separate from changing the page size', async () => {
    const { host, receivedPage, receivedSize } = await setup(110);
    const next = host.querySelector<HTMLButtonElement>('button[aria-label="Next"]');
    expect(next?.disabled).toBe(false);
    next?.click();
    expect(receivedPage).toHaveBeenCalledExactlyOnceWith(2);
    expect(receivedSize).not.toHaveBeenCalled();
  });
});
