import { describe, expect, it, vi } from 'vitest';

import {
  handleComboboxKeydown,
  nextComboboxIndex,
  scrollComboboxOptionIntoView,
} from './combobox-navigation.util';

describe('combobox-navigation.util', () => {
  it('computes next index for ArrowDown, ArrowUp, Home, and End when open or closed', () => {
    expect(nextComboboxIndex('ArrowDown', -1, 0, false)).toBeNull();
    expect(nextComboboxIndex('ArrowDown', -1, 3, false)).toBe(0);
    expect(nextComboboxIndex('ArrowUp', -1, 3, false)).toBe(2);
    expect(nextComboboxIndex('ArrowDown', 0, 3, true)).toBe(1);
    expect(nextComboboxIndex('ArrowDown', 2, 3, true)).toBe(0);
    expect(nextComboboxIndex('ArrowUp', 0, 3, true)).toBe(2);
    expect(nextComboboxIndex('Home', 2, 3, true)).toBe(0);
    expect(nextComboboxIndex('End', 0, 3, true)).toBe(2);
    expect(nextComboboxIndex('Home', 0, 3, false)).toBeNull();
  });

  it('scrolls the active combobox option into view on microtask', async () => {
    const scrollIntoView = vi.fn();
    const fakeDoc = {
      getElementById: vi.fn(() => ({ scrollIntoView })),
    } as unknown as Document;

    scrollComboboxOptionIntoView('opt-4', fakeDoc);
    await Promise.resolve();

    expect(fakeDoc.getElementById).toHaveBeenCalledWith('opt-4');
    expect(scrollIntoView).toHaveBeenCalledWith({ block: 'nearest' });
  });

  it('handles Escape and Enter with stopPropagation so parent dialogs stay open', () => {
    let open = true;
    let active = 1;
    const selected: string[] = [];
    const baseConfig = () => ({
      items: ['Alpha', 'Beta', 'Gamma'],
      isOpen: open,
      activeIndex: active,
      optionId: (i: number) => `opt-${i}`,
      setOpen: (v: boolean) => {
        open = v;
      },
      setActiveIndex: (i: number) => {
        active = i;
      },
      onSelect: (v: string) => selected.push(v),
    });

    const enter = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
    const stopEnter = vi.spyOn(enter, 'stopPropagation');
    expect(handleComboboxKeydown(enter, baseConfig())).toBe(true);
    expect(enter.defaultPrevented).toBe(true);
    expect(stopEnter).toHaveBeenCalled();
    expect(selected).toEqual(['Beta']);

    const esc = new KeyboardEvent('keydown', { key: 'Escape', cancelable: true });
    const stopEsc = vi.spyOn(esc, 'stopPropagation');
    expect(handleComboboxKeydown(esc, baseConfig())).toBe(true);
    expect(esc.defaultPrevented).toBe(true);
    expect(stopEsc).toHaveBeenCalled();
    expect(open).toBe(false);
    expect(active).toBe(-1);
  });
});
