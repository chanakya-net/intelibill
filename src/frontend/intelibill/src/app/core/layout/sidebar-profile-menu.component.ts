import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronsUpDown, LucideDynamicIcon } from '@lucide/angular';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';

import {
  NATIVE_LANGUAGE_NAMES,
  SUPPORTED_LANGUAGES,
  type SupportedLanguage,
} from '../i18n/language.constants';
import type { ShellProfileAction } from './shell-menu.service';

@Component({
  selector: 'app-sidebar-profile-menu',
  standalone: true,
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    FormsModule,
    IbThemeToggleComponent,
    LucideChevronsUpDown,
    LucideDynamicIcon,
    TranslocoPipe,
  ],
  templateUrl: './sidebar-profile-menu.component.html',
  styleUrl: './sidebar-profile-menu.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SidebarProfileMenuComponent {
  readonly actions = input<readonly ShellProfileAction[]>([]);
  readonly collapsed = input(false);
  readonly profileInitials = input('U');
  readonly profileDisplayName = input('');
  readonly currentLanguage = input<string>('en-IN');

  readonly languageSelected = output<SupportedLanguage>();

  readonly isOpen = signal(false);
  readonly languages = SUPPORTED_LANGUAGES.map((code) => ({
    code,
    label: NATIVE_LANGUAGE_NAMES[code] ?? code,
  }));

  toggleMenu(): void {
    this.isOpen.update((open) => !open);
  }

  onPopoverStateChanged(state: 'open' | 'closed'): void {
    const open = state === 'open';
    if (this.isOpen() !== open) {
      this.isOpen.set(open);
    }
  }

  onPopoverClosed(): void {
    if (this.isOpen()) {
      this.isOpen.set(false);
    }
  }

  onActionClick(action: ShellProfileAction): void {
    this.isOpen.set(false);
    action.run();
  }

  onLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.languageSelected.emit(select.value as SupportedLanguage);
  }
}
