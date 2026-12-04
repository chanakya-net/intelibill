/**
 * Shared keyboard-navigation helpers for native input[role="combobox"] dropdowns.
 */

export interface ComboboxKeydownConfig<T> {
  readonly items: readonly T[];
  readonly isOpen: boolean;
  readonly activeIndex: number;
  readonly optionId: (index: number) => string;
  readonly setOpen: (open: boolean) => void;
  readonly setActiveIndex: (index: number) => void;
  readonly onSelect: (item: T) => void;
}

export function nextComboboxIndex(
  key: string,
  currentIndex: number,
  optionCount: number,
  isOpen: boolean,
): number | null {
  if (optionCount <= 0) {
    return null;
  }
  if (key === 'ArrowDown') {
    return !isOpen || currentIndex < 0 ? 0 : (currentIndex + 1) % optionCount;
  }
  if (key === 'ArrowUp') {
    return !isOpen || currentIndex <= 0 ? optionCount - 1 : currentIndex - 1;
  }
  if (isOpen && key === 'Home') {
    return 0;
  }
  if (isOpen && key === 'End') {
    return optionCount - 1;
  }
  return null;
}

export function scrollComboboxOptionIntoView(
  optionId: string,
  doc: Document | null | undefined = globalThis.document,
): void {
  if (!doc) {
    return;
  }
  queueMicrotask(() => {
    const option = doc.getElementById(optionId);
    if (option && typeof option.scrollIntoView === 'function') {
      option.scrollIntoView({ block: 'nearest' });
    }
  });
}

export function handleComboboxKeydown<T>(
  event: KeyboardEvent,
  config: ComboboxKeydownConfig<T>,
): boolean {
  const isOpen = config.isOpen && config.items.length > 0;
  const next = nextComboboxIndex(event.key, config.activeIndex, config.items.length, isOpen);
  if (next !== null) {
    event.preventDefault();
    if (!config.isOpen) {
      config.setOpen(true);
    }
    config.setActiveIndex(next);
    scrollComboboxOptionIntoView(
      config.optionId(next),
      (event.currentTarget as Element | null)?.ownerDocument,
    );
    return true;
  }
  if (event.key === 'Enter' && isOpen && config.activeIndex >= 0 && config.activeIndex < config.items.length) {
    event.preventDefault();
    event.stopPropagation();
    config.onSelect(config.items[config.activeIndex]);
    return true;
  }
  if (event.key === 'Escape' && config.isOpen) {
    event.preventDefault();
    event.stopPropagation();
    config.setOpen(false);
    config.setActiveIndex(-1);
    return true;
  }
  return false;
}
