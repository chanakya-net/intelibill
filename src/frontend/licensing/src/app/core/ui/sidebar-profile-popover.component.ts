import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';
import { IbThemeToggleComponent } from '@intelibill/ui/shell';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronsUpDown, LucideLogOut, LucideMonitor, LucideShield } from '@lucide/angular';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';

import { ADMIN_NOTIFICATION_LANGUAGES } from '../i18n/admin-languages';

@Component({
  selector: 'adm-sidebar-profile-popover',
  standalone: true,
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    IbThemeToggleComponent,
    LucideChevronsUpDown,
    LucideLogOut,
    LucideMonitor,
    LucideShield,
    TranslocoPipe,
  ],
  templateUrl: './sidebar-profile-popover.component.html',
  styleUrl: './sidebar-profile-popover.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SidebarProfilePopoverComponent {
  readonly collapsed = input(false);
  readonly grantCount = input.required<number>();
  readonly grantSummaryKey = input.required<string>();
  readonly currentLanguage = input.required<string>();
  readonly languageSelected = output<string>();
  readonly openSessions = output<void>();
  readonly signOut = output<void>();

  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly isOpen = signal(false);

  protected onStateChanged(state: 'open' | 'closed'): void {
    this.isOpen.set(state === 'open');
  }

  protected onLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement | null;
    if (select?.value) {
      this.languageSelected.emit(select.value);
    }
  }

  protected onOpenSessions(): void {
    this.isOpen.set(false);
    this.openSessions.emit();
  }

  protected onSignOut(): void {
    this.isOpen.set(false);
    this.signOut.emit();
  }
}
