import { A11yModule } from '@angular/cdk/a11y';
import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, effect, inject, input, output } from '@angular/core';
import { LucideX } from '@lucide/angular';

export type IbDialogSize = 'sm' | 'md' | 'lg' | 'xl';

let nextDialogId = 0;

@Component({
  selector: 'ib-dialog',
  standalone: true,
  imports: [A11yModule, LucideX],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ib-dialog.component.html',
})
export class IbDialogComponent {
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly open = input(false);
  readonly title = input.required<string>();
  readonly eyebrow = input('');
  readonly subtitle = input('');
  readonly size = input<IbDialogSize>('md');
  readonly closeLabel = input('');
  readonly dismissible = input(true);
  readonly showFooter = input(true);
  readonly busy = input(false);

  readonly closed = output<void>();

  readonly titleId = `ib-dialog-title-${++nextDialogId}`;
  private previouslyFocused: HTMLElement | null = null;

  constructor() {
    effect(() => {
      if (this.open()) {
        const active = this.document.activeElement;
        this.previouslyFocused = active instanceof HTMLElement ? active : null;
        setTimeout(() => {
          const preferred = this.host.nativeElement.querySelector<HTMLElement>('[data-dialog-initial-focus]');
          preferred?.focus();
        }, 0);
      } else if (this.previouslyFocused) {
        const target = this.previouslyFocused;
        this.previouslyFocused = null;
        queueMicrotask(() => {
          const fallback =
            this.document.querySelector<HTMLElement>('[data-dialog-focus-fallback]') ??
            this.document.querySelector<HTMLElement>('main h1') ??
            this.document.querySelector<HTMLElement>('h1');
          const next = target.isConnected && !target.matches(':disabled') ? target : fallback;
          if (next?.matches('h1, h2') && !next.hasAttribute('tabindex')) {
            next.tabIndex = -1;
          }
          next?.focus();
        });
      }
    });

    const win = this.document.defaultView;
    if (win) {
      const onKeydown = (event: KeyboardEvent) => {
        if (event.key === 'Escape' && this.open() && this.dismissible() && !this.busy()) {
          event.preventDefault();
          this.closed.emit();
        }
      };
      win.addEventListener('keydown', onKeydown);
      this.destroyRef.onDestroy(() => win.removeEventListener('keydown', onKeydown));
    }
  }

  onBackdropClick(event: MouseEvent): void {
    if (event.target === event.currentTarget && this.dismissible() && !this.busy()) {
      this.closed.emit();
    }
  }

  requestClose(): void {
    if (!this.busy()) {
      this.closed.emit();
    }
  }
}
