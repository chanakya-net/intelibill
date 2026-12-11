import { DOCUMENT } from '@angular/common';
import {
  type ElementRef,
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  input,
  linkedSignal,
  output,
  untracked,
  viewChild,
} from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { BrnPopover, BrnPopoverContent } from '@spartan-ng/brain/popover';

import type { HsnSuggestion } from '../../services/inventory.models';

let nextPopupId = 0;

/**
 * Lists HSN-code-and-GST-rate pairs next to a form field when a lookup found more than one. Up and Down move
 * the highlight, Enter or a click picks the row, and Escape closes it. A combobox anchor can retain focus.
 */
@Component({
  selector: 'app-hsn-suggestion-popup',
  standalone: true,
  imports: [BrnPopover, BrnPopoverContent, TranslocoPipe],
  templateUrl: './hsn-suggestion-popup.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class HsnSuggestionPopupComponent {
  private readonly document = inject(DOCUMENT);

  /** The field the popup hangs from, normally the HSN input. */
  readonly anchor = input.required<HTMLElement | null>();
  readonly focusTarget = input<'anchor' | 'listbox'>('listbox');
  /** A new array opens the popup when it holds more than one pair. */
  readonly suggestions = input<readonly HsnSuggestion[]>([]);

  readonly selected = output<HsnSuggestion>();
  readonly dismissed = output<void>();

  readonly listId = `hsn-suggestion-list-${++nextPopupId}`;
  readonly isOpen = linkedSignal(() => this.suggestions().length > 1);
  readonly activeIndex = linkedSignal<number>(() => (this.suggestions().length > 0 ? 0 : -1));

  private readonly listbox = viewChild<ElementRef<HTMLElement>>('listbox');
  private returnFocusTo: HTMLElement | null = null;

  constructor() {
    // Runs before the popover is told to open, so it is placed against the field's final position: in a
    // long dialog on a small screen the field may be scrolled out of view when the lookup answers.
    effect(() => {
      if (this.isOpen() && this.focusTarget() === 'listbox') {
        untracked(() => this.revealAnchor());
      }
    });
    effect(() => {
      const list = this.listbox()?.nativeElement;
      if (list && this.focusTarget() === 'listbox') {
        untracked(() => this.takeFocus(list));
      }
    });
  }

  optionId(index: number): string {
    return `${this.listId}-option-${index}`;
  }

  onKeydown(event: KeyboardEvent): void {
    if (!this.isOpen() || (this.focusTarget() === 'anchor' && event.key === 'Tab')) {
      return;
    }
    const count = this.suggestions().length;
    const current = this.activeIndex();
    const moves: Record<string, number> = {
      ArrowDown: (current + 1) % count,
      ArrowUp: (current - 1 + count) % count,
      Home: 0,
      End: count - 1,
    };

    if (event.key in moves) {
      this.handled(event);
      this.setActive(moves[event.key]);
    } else if (event.key === 'Enter') {
      this.handled(event);
      this.choose(this.suggestions()[current]);
    } else if (event.key === 'Escape' || event.key === 'Tab') {
      this.handled(event);
      this.dismiss();
    }
  }

  choose(suggestion: HsnSuggestion): void {
    this.close();
    this.selected.emit(suggestion);
  }

  dismiss(): void {
    this.close();
    this.dismissed.emit();
  }

  /** The popover closed itself, for example on a click outside it. Focus is already where the user put it. */
  onPopoverClosed(): void {
    if (this.isOpen()) {
      this.isOpen.set(false);
      this.returnFocusTo = null;
      this.dismissed.emit();
    }
  }

  setActive(index: number): void {
    this.activeIndex.set(index);
    queueMicrotask(() => {
      const option = this.document.getElementById(this.optionId(index));
      if (option && typeof option.scrollIntoView === 'function') {
        option.scrollIntoView({ block: 'nearest' });
      }
    });
  }

  private revealAnchor(): void {
    const anchor = this.anchor();
    if (anchor && typeof anchor.scrollIntoView === 'function') {
      anchor.scrollIntoView({ block: 'center' });
    }
  }

  private takeFocus(list: HTMLElement): void {
    const focused = this.document.activeElement;
    this.returnFocusTo =
      focused instanceof HTMLElement && focused !== this.document.body ? focused : null;
    list.focus();
  }

  private close(): void {
    const target = this.returnFocusTo?.isConnected ? this.returnFocusTo : this.anchor();
    this.returnFocusTo = null;
    this.isOpen.set(false);
    target?.focus();
  }

  // Enter would submit the form behind the popup and Escape would close the dialog that holds it.
  private handled(event: KeyboardEvent): void {
    event.preventDefault();
    event.stopPropagation();
  }
}
