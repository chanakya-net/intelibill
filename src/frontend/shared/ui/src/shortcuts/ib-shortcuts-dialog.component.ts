import { A11yModule } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { LucideKeyboard, LucideX } from '@lucide/angular';

import { IbKbdComponent } from './ib-kbd.component';
import { IbShortcutRegistryService } from './ib-shortcut-registry.service';

@Component({
  selector: 'ib-shortcuts-dialog',
  standalone: true,
  imports: [A11yModule, IbKbdComponent, LucideKeyboard, LucideX],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ib-shortcuts-dialog.component.html',
})
export class IbShortcutsDialogComponent {
  protected readonly registry = inject(IbShortcutRegistryService);

  readonly title = input('');
  readonly subtitle = input('');
  readonly closeLabel = input('');
  readonly emptyLabel = input('');

  onBackdropClick(event: MouseEvent): void {
    if (event.target === event.currentTarget) {
      this.registry.closeCheatsheet();
    }
  }
}
