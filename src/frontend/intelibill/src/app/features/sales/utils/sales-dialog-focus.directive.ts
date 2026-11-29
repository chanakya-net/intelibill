import { DOCUMENT } from '@angular/common';
import { Directive, ElementRef, Input, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { fromEvent } from 'rxjs';

function captureActiveElement(document: Document): HTMLElement | null {
  const active = document.activeElement;
  return active instanceof HTMLElement && active !== document.body ? active : null;
}

function canFocusElement(element: HTMLElement | null): element is HTMLElement {
  return (
    !!element?.isConnected &&
    !element.matches(':disabled, [aria-disabled="true"]') &&
    !element.closest('[inert], [hidden]')
  );
}

function restoreFocusTarget(opener: HTMLElement | null, fallback: HTMLElement | null): void {
  const target = canFocusElement(opener) ? opener : canFocusElement(fallback) ? fallback : null;
  if (target?.matches('h1, h2') && !target.hasAttribute('tabindex')) {
    target.tabIndex = -1;
  }
  target?.focus();
}

@Directive({
  selector: 'ib-dialog[appSalesDialogFocus]',
  standalone: true,
})
export class SalesDialogFocusDirective {
  private readonly document = inject(DOCUMENT);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  private readonly visibleSignal = signal(false);
  private opener: HTMLElement | null = null;
  private isOpen = false;
  private pendingRestoreOpener: HTMLElement | null = null;
  private shouldRestore = false;

  @Input() set appSalesDialogFocus(visible: boolean) {
    if (visible && !this.isOpen) {
      const active = captureActiveElement(this.document);
      if (active && !this.containsActiveElement(active)) {
        this.opener = active;
      }
      this.isOpen = true;
      this.shouldRestore = false;
      this.pendingRestoreOpener = null;
    } else if (!visible && this.isOpen) {
      this.isOpen = false;
      this.pendingRestoreOpener = this.opener;
      this.opener = null;
      this.shouldRestore = true;
    }
    this.visibleSignal.set(visible);
  }

  constructor() {
    effect(() => {
      const visible = this.visibleSignal();
      if (visible) {
        queueMicrotask(() => this.focusInitialElement());
        return;
      }

      if (this.shouldRestore) {
        this.shouldRestore = false;
        const savedOpener = this.pendingRestoreOpener;
        this.pendingRestoreOpener = null;
        queueMicrotask(() => {
          if (this.isOpen) {
            return;
          }
          const fallback =
            this.document.querySelector<HTMLElement>('[data-dialog-focus-fallback]') ??
            this.document.querySelector<HTMLElement>('main h1') ??
            this.document.querySelector<HTMLElement>('h1');
          restoreFocusTarget(savedOpener, fallback);
        });
      }
    });

    fromEvent(this.document, 'focusin')
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        const active = captureActiveElement(this.document);
        if (!this.isOpen && active && !this.containsActiveElement(active)) {
          this.opener = active;
        }
      });

    fromEvent<FocusEvent>(this.document, 'focusout')
      .pipe(takeUntilDestroyed())
      .subscribe((event) => {
        const previous = event.target;
        const dialog = this.dialogContainer();
        if (!(previous instanceof HTMLElement) || !dialog?.contains(previous)) {
          return;
        }
        queueMicrotask(() => {
          if (
            !this.isOpen ||
            !dialog ||
            (this.document.activeElement !== this.document.body &&
              this.document.activeElement !== previous) ||
            (previous.isConnected && !previous.matches(':disabled'))
          ) {
            return;
          }
          (dialog.querySelector<HTMLElement>('[data-dialog-initial-focus]') ?? dialog).focus();
        });
      });
  }

  private dialogContainer(): HTMLElement | null {
    const dialogs = this.document.querySelectorAll<HTMLElement>(
      '.cdk-overlay-container [role="dialog"]',
    );
    if (dialogs.length > 0) {
      return dialogs[dialogs.length - 1];
    }
    return (
      this.host.nativeElement.querySelector<HTMLElement>('[role="dialog"]') ??
      this.document.querySelector<HTMLElement>('[role="dialog"]')
    );
  }

  private containsActiveElement(active: HTMLElement): boolean {
    return (
      this.host.nativeElement.contains(active) ||
      !!this.dialogContainer()?.contains(active)
    );
  }

  private focusInitialElement(): void {
    if (!this.isOpen) {
      return;
    }
    const container = this.dialogContainer();
    if (!container) {
      return;
    }
    const target =
      container.querySelector<HTMLElement>('[data-dialog-initial-focus]') ??
      container.querySelector<HTMLElement>(
        'input:not(:disabled), [role="button"]:not([aria-disabled="true"]), button:not(:disabled)',
      ) ??
      container;
    if (target === container && !target.hasAttribute('tabindex')) {
      target.tabIndex = -1;
    }
    target.focus();
  }
}
