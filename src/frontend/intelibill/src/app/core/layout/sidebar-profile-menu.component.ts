import { ChangeDetectionStrategy, Component, ElementRef, HostListener, inject, input, output, signal } from '@angular/core';
import { IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronsUpDown, LucideDynamicIcon } from '@lucide/angular';

import {
  NATIVE_LANGUAGE_NAMES,
  SUPPORTED_LANGUAGES,
  type SupportedLanguage,
} from '../i18n/language.constants';
import type { ShellProfileAction } from './shell-menu.service';

@Component({
  selector: 'app-sidebar-profile-menu',
  standalone: true,
  imports: [IbThemeToggleComponent, LucideChevronsUpDown, LucideDynamicIcon, TranslocoPipe],
  templateUrl: './sidebar-profile-menu.component.html',
  styleUrl: './sidebar-profile-menu.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SidebarProfileMenuComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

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

  onActionClick(action: ShellProfileAction): void {
    this.isOpen.set(false);
    action.run();
  }

  onLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.languageSelected.emit(select.value as SupportedLanguage);
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (!this.isOpen()) {
      return;
    }
    const target = event.target as Node | null;
    if (target && !this.host.nativeElement.contains(target)) {
      this.isOpen.set(false);
    }
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.isOpen()) {
      this.isOpen.set(false);
    }
  }
}
