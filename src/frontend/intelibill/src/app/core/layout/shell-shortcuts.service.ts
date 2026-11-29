import { DestroyRef, Injectable, effect, inject } from '@angular/core';
import { Router } from '@angular/router';
import {
  IbShortcutRegistryService,
  IbThemeService,
  type IbCommandItem,
  type IbShortcutEntry,
} from '@intelibill/ui';
import { LucideKeyboard, LucideMoon, LucidePlus } from '@lucide/angular';

import { LocalizationService } from '../i18n/localization.service';
import { ShellMenuService } from './shell-menu.service';

@Injectable()
export class ShellShortcutsService {
  private readonly registry = inject(IbShortcutRegistryService);
  private readonly theme = inject(IbThemeService);
  private readonly menuService = inject(ShellMenuService);
  private readonly localization = inject(LocalizationService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  private cleanupShortcuts: (() => void) | null = null;
  private cleanupCommands: (() => void) | null = null;

  start(): void {
    effect(() => {
      const groups = this.menuService.navGroups();
      const canCreateSale = this.menuService.canCreateSale();
      this.localization.currentLanguage();

      this.cleanupShortcuts?.();
      this.cleanupCommands?.();

      const globalGroup = this.t('shell.shortcutGroups.global');
      const navGroup = this.t('shell.shortcutGroups.navigation');

      const shortcuts: IbShortcutEntry[] = [
        {
          id: 'shell-palette',
          keys: 'Mod+K',
          label: this.t('shell.commandPaletteTitle'),
          group: globalGroup,
          run: () => this.registry.togglePalette(),
        },
        {
          id: 'shell-cheatsheet',
          keys: '?',
          displayKeys: ['?'],
          label: this.t('shell.shortcutsOpen'),
          group: globalGroup,
          run: () => this.registry.toggleCheatsheet(),
        },
        {
          id: 'shell-theme',
          keys: 'Alt+M',
          label: this.t('shell.theme.cycle'),
          group: globalGroup,
          run: () => {
            this.theme.cyclePreference();
          },
        },
      ];

      const commands: IbCommandItem[] = [];

      if (canCreateSale) {
        shortcuts.push({
          id: 'nav-new-sale',
          keys: 'F2',
          displayKeys: ['F2'],
          label: this.t('shell.newSale'),
          group: navGroup,
          allowInInputs: true,
          run: () => void this.router.navigateByUrl('/sales/new'),
        });
        commands.push({
          id: 'cmd-new-sale',
          label: this.t('shell.newSale'),
          group: this.t('shell.navGroups.counter'),
          icon: LucidePlus.icon,
          shortcut: ['F2'],
          keywords: ['pos', 'bill', 'invoice', 'sale', 'checkout'],
          run: () => void this.router.navigateByUrl('/sales/new'),
        });
      }

      for (const group of groups) {
        for (const item of group.items) {
          commands.push({
            id: `cmd-${item.id}`,
            label: item.label,
            group: group.label,
            icon: item.icon,
            shortcut: item.shortcut ? [...item.shortcut] : undefined,
            keywords: [item.route],
            run: () => void this.router.navigateByUrl(item.route),
          });

          if (item.shortcut && item.shortcut.length === 2 && item.shortcut[0] === 'Alt') {
            const combo = `Alt+${item.shortcut[1]}`;
            shortcuts.push({
              id: `nav-${item.id}`,
              keys: combo,
              label: item.label,
              group: navGroup,
              run: () => void this.router.navigateByUrl(item.route),
            });
          }
        }
      }

      commands.push(
        {
          id: 'cmd-cycle-theme',
          label: this.t('shell.theme.cycle'),
          group: globalGroup,
          icon: LucideMoon.icon,
          shortcut: this.registry.formatCombo('Alt+M'),
          keywords: ['dark', 'light', 'theme', 'appearance'],
          run: () => {
            this.theme.cyclePreference();
          },
        },
        {
          id: 'cmd-shortcuts',
          label: this.t('shell.shortcutsOpen'),
          group: globalGroup,
          icon: LucideKeyboard.icon,
          shortcut: ['?'],
          keywords: ['keyboard', 'help', 'hotkeys'],
          run: () => this.registry.openCheatsheet(),
        },
      );

      this.cleanupShortcuts = this.registry.registerMany(shortcuts);
      this.cleanupCommands = this.registry.registerCommands(commands);
    });

    this.destroyRef.onDestroy(() => {
      this.cleanupShortcuts?.();
      this.cleanupCommands?.();
    });
  }

  private t(key: string): string {
    return this.localization.translate(key);
  }
}
