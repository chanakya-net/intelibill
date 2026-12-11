import { consoleIcon } from '../../console-icon';
import type { Router } from '@angular/router';
import type { IbShortcutRegistryService, IbThemeService, IbCommandItem, IbShortcutEntry } from '@intelibill/ui';
import type { TranslocoService } from '@jsverse/transloco';
import { LucideKeyboard, LucideMoon } from '@lucide/icons';

import type { ConsoleNavGroup } from '../../console-navigation';

const sidebarCollapseKey = 'intelibill.licensing.sidebar-collapsed.v1';

export function readSidebarCollapsed(): boolean {
  try {
    return typeof localStorage !== 'undefined' && localStorage.getItem(sidebarCollapseKey) === 'true';
  } catch {
    return false;
  }
}

export function writeSidebarCollapsed(collapsed: boolean): void {
  try {
    if (typeof localStorage !== 'undefined') {
      localStorage.setItem(sidebarCollapseKey, String(collapsed));
    }
  } catch {
    // Ignore storage quota or privacy restrictions; state remains active in memory.
  }
}

export interface ConsoleShortcutDeps {
  readonly groups: readonly ConsoleNavGroup[];
  readonly router: Router;
  readonly shortcuts: IbShortcutRegistryService;
  readonly theme: IbThemeService;
  readonly transloco: TranslocoService;
}

export function buildConsoleShortcuts(deps: ConsoleShortcutDeps): IbShortcutEntry[] {
  const { groups, router, shortcuts, theme, transloco } = deps;
  const globalGroup = transloco.translate('console.shell.shortcutGroupGlobal');
  const navGroup = transloco.translate('console.shell.shortcutGroupNavigation');
  const entries: IbShortcutEntry[] = [
    {
      id: 'adm-palette',
      keys: 'Mod+K',
      label: transloco.translate('console.shell.commandPaletteTitle'),
      group: globalGroup,
      run: () => shortcuts.togglePalette(),
    },
    {
      id: 'adm-shortcuts',
      keys: '?',
      displayKeys: ['?'],
      label: transloco.translate('console.shell.shortcuts'),
      group: globalGroup,
      run: () => shortcuts.toggleCheatsheet(),
    },
    {
      id: 'adm-theme',
      keys: 'Alt+Shift+M',
      label: transloco.translate('console.shell.themeCycle'),
      group: globalGroup,
      run: () => theme.cyclePreference(),
    },
  ];
  for (const group of groups) {
    for (const item of group.items) {
      if (item.shortcut?.length) {
        entries.push({
          id: `adm-nav-${item.route}`,
          keys: item.shortcut.join('+'),
          label: transloco.translate(item.labelKey),
          group: navGroup,
          run: () => void router.navigateByUrl(item.route),
        });
      }
    }
  }
  return entries;
}

export function buildConsoleCommands(deps: ConsoleShortcutDeps): IbCommandItem[] {
  const { groups, router, shortcuts, theme, transloco } = deps;
  const globalGroup = transloco.translate('console.shell.shortcutGroupGlobal');
  const commands: IbCommandItem[] = [];
  for (const group of groups) {
    const groupLabel = transloco.translate(group.headingKey);
    for (const item of group.items) {
      commands.push({
        id: `adm-cmd-${item.route}`,
        label: transloco.translate(item.labelKey),
        group: groupLabel,
        icon: item.icon,
        shortcut: item.shortcut ? [...item.shortcut] : undefined,
        keywords: [item.route],
        run: () => void router.navigateByUrl(item.route),
      });
    }
  }
  commands.push(
    {
      id: 'adm-cmd-theme',
      label: transloco.translate('console.shell.themeCycle'),
      group: globalGroup,
      icon: consoleIcon(LucideMoon),
      shortcut: shortcuts.formatCombo('Alt+Shift+M'),
      keywords: ['theme', 'dark', 'light'],
      run: () => theme.cyclePreference(),
    },
    {
      id: 'adm-cmd-shortcuts',
      label: transloco.translate('console.shell.shortcuts'),
      group: globalGroup,
      icon: consoleIcon(LucideKeyboard),
      shortcut: ['?'],
      keywords: ['keyboard', 'help'],
      run: () => shortcuts.openCheatsheet(),
    },
  );
  return commands;
}
