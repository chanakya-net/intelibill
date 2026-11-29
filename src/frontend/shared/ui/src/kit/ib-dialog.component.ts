import { A11yModule } from '@angular/cdk/a11y';
import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, input, output } from '@angular/core';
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
      } else if (this.previouslyFocused) {
        const target = this.previouslyFocused;
        this.previouslyFocused = null;
        queueMicrotask(() => target.focus());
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
