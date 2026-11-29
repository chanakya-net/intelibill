import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import {
  FormSectionStylesComponent,
  IbButtonDirective,
  IbCommandPaletteComponent,
  IbConfirmHostComponent,
  IbKbdComponent,
  IbShortcutRegistryService,
  IbShortcutsDialogComponent,
  IbThemeService,
  IbThemeToggleComponent,
  IbToastHostComponent,
  type IbCommandItem,
  type IbShortcutEntry,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideDynamicIcon,
  LucideGlobe,
  LucideKeyboard,
  LucideLogOut,
  LucideMenu,
  LucideMoon,
  LucideSearch,
  LucideX,
} from '@lucide/angular';
import { filter, map, startWith } from 'rxjs';

import { consoleNavGroups } from './console-navigation';
import { ADMIN_NOTIFICATION_LANGUAGES, injectAdminLanguage } from './core/i18n/admin-languages';
import { AdminSessionService } from './features/auth/admin-session.service';

const narrowQuery = '(max-width: 960px)';
const focusableSelector = 'a[href], button:not([disabled]), select, input, [tabindex]:not([tabindex="-1"])';

@Component({
  selector: 'adm-root',
  standalone: true,
  imports: [
    FormSectionStylesComponent,
    IbButtonDirective,
    IbCommandPaletteComponent,
    IbConfirmHostComponent,
    IbKbdComponent,
    IbShortcutsDialogComponent,
    IbThemeToggleComponent,
    IbToastHostComponent,
    LucideDynamicIcon,
    LucideGlobe,
    LucideKeyboard,
    LucideLogOut,
    LucideMenu,
    LucideSearch,
    LucideX,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    TranslocoPipe,
  ],
  styleUrl: './app.css',
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  protected readonly session = inject(AdminSessionService);
  protected readonly shortcutsRegistry = inject(IbShortcutRegistryService);
  private readonly theme = inject(IbThemeService);
  private readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly language = injectAdminLanguage();
  protected readonly languages = ADMIN_NOTIFICATION_LANGUAGES;
  protected readonly cmdkKeys = this.shortcutsRegistry.formatCombo('Mod+K');

  private readonly sidebar = viewChild<ElementRef<HTMLElement>>('sidebar');
  private readonly drawerClose = viewChild<ElementRef<HTMLButtonElement>>('drawerClose');
  private readonly menuToggle = viewChild<ElementRef<HTMLButtonElement>>('menuToggle');
  private readonly content = viewChild<ElementRef<HTMLElement>>('content');

  protected readonly mobileNavOpen = signal(false);
  protected readonly langMenuOpen = signal(false);
  protected readonly narrow = signal(false);
  protected readonly activeLanguageLabel = computed(() => {
    const code = this.language();
    return this.languages.find((item) => item.code === code)?.label ?? code;
  });
  protected readonly drawerHidden = computed(() => this.narrow() && !this.mobileNavOpen());
  protected readonly drawerModal = computed(() => this.narrow() && this.mobileNavOpen());

  private readonly currentUrl = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
      startWith(this.router.url),
    ),
    { initialValue: this.router.url },
  );

  protected readonly showConsoleShell = computed(() => {
    if (this.session.state() !== 'authenticated') {
      return false;
    }
    return !this.currentUrl().startsWith('/auth/');
  });

  protected readonly grantCount = computed(() => this.session.capabilities().length);
  protected readonly grantSummaryKey = computed(() => {
    const count = this.grantCount();
    return count === 0 ? 'console.shell.noGrants' : count === 1 ? 'console.shell.oneGrant' : 'console.shell.grantCount';
  });

  protected readonly navGroups = computed(() => consoleNavGroups(this.session.capabilities()));

  private cleanupShortcuts: (() => void) | null = null;
  private cleanupCommands: (() => void) | null = null;

  constructor() {
    effect(() => {
      if (this.session.signOutNotice() && !this.router.url.startsWith('/auth/')) {
        void this.router.navigateByUrl('/auth/sign-in', { replaceUrl: true });
      }
    });
    effect(() => {
      this.currentUrl();
      this.mobileNavOpen.set(false);
    });
    effect(() => {
      if (typeof document !== 'undefined') {
        document.documentElement.lang = this.language();
      }
    });
    this.syncShortcutsAndCommands();
    this.watchViewport();
    this.focusDestinationAfterNavigation();
  }

  protected toggleLangMenu(): void {
    this.langMenuOpen.update((open) => !open);
  }

  protected selectLanguage(code: string): void {
    this.langMenuOpen.set(false);
    this.transloco.setActiveLang(code);
  }

  protected toggleMobileNav(): void {
    if (this.mobileNavOpen()) {
      this.closeMobileNav(true);
      return;
    }
    this.mobileNavOpen.set(true);
    afterNextRender(() => {
      if (!this.sidebar()?.nativeElement.contains(document.activeElement)) {
        this.drawerClose()?.nativeElement.focus();
      }
    }, { injector: this.injector });
  }

  protected closeMobileNav(restoreFocus = false): void {
    const wasModal = this.drawerModal();
    this.mobileNavOpen.set(false);
    if (restoreFocus && wasModal) {
      afterNextRender(() => this.menuToggle()?.nativeElement.focus(), { injector: this.injector });
    }
  }

  protected onNavigate(): void {
    if (!this.drawerModal()) {
      return;
    }
    this.mobileNavOpen.set(false);
    this.focusContent();
  }

  protected onDrawerKeydown(event: KeyboardEvent): void {
    if (!this.drawerModal()) {
      return;
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      this.closeMobileNav(true);
    } else if (event.key === 'Tab') {
      this.trapTab(event);
    }
  }

  private syncShortcutsAndCommands(): void {
    effect(() => {
      const groups = this.navGroups();
      const authenticated = this.showConsoleShell();
      this.language();

      this.cleanupShortcuts?.();
      this.cleanupCommands?.();
      if (!authenticated) {
        return;
      }

      const globalGroup = this.transloco.translate('console.shell.shortcutGroupGlobal');
      const navGroup = this.transloco.translate('console.shell.shortcutGroupNavigation');
      const shortcuts: IbShortcutEntry[] = [
        {
          id: 'adm-palette',
          keys: 'Mod+K',
          label: this.transloco.translate('console.shell.commandPaletteTitle'),
          group: globalGroup,
          run: () => this.shortcutsRegistry.togglePalette(),
        },
        {
          id: 'adm-shortcuts',
          keys: '?',
          displayKeys: ['?'],
          label: this.transloco.translate('console.shell.shortcuts'),
          group: globalGroup,
          run: () => this.shortcutsRegistry.toggleCheatsheet(),
        },
        {
          id: 'adm-theme',
          keys: 'Alt+M',
          label: this.transloco.translate('console.shell.themeCycle'),
          group: globalGroup,
          run: () => {
            this.theme.cyclePreference();
          },
        },
      ];

      const commands: IbCommandItem[] = [];
      for (const group of groups) {
        const groupLabel = this.transloco.translate(group.headingKey);
        for (const item of group.items) {
          const itemLabel = this.transloco.translate(item.labelKey);
          commands.push({
            id: `adm-cmd-${item.route}`,
            label: itemLabel,
            group: groupLabel,
            icon: item.icon,
            shortcut: item.shortcut ? [...item.shortcut] : undefined,
            keywords: [item.route],
            run: () => void this.router.navigateByUrl(item.route),
          });

          if (item.shortcut?.length === 2 && item.shortcut[0] === 'Alt') {
            shortcuts.push({
              id: `adm-nav-${item.route}`,
              keys: `Alt+${item.shortcut[1]}`,
              label: itemLabel,
              group: navGroup,
              run: () => void this.router.navigateByUrl(item.route),
            });
          }
        }
      }

      commands.push(
        {
          id: 'adm-cmd-theme',
          label: this.transloco.translate('console.shell.themeCycle'),
          group: globalGroup,
          icon: LucideMoon.icon,
          shortcut: this.shortcutsRegistry.formatCombo('Alt+M'),
          keywords: ['theme', 'dark', 'light'],
          run: () => {
            this.theme.cyclePreference();
          },
        },
        {
          id: 'adm-cmd-shortcuts',
          label: this.transloco.translate('console.shell.shortcuts'),
          group: globalGroup,
          icon: LucideKeyboard.icon,
          shortcut: ['?'],
          keywords: ['keyboard', 'help'],
          run: () => this.shortcutsRegistry.openCheatsheet(),
        },
      );

      this.cleanupShortcuts = this.shortcutsRegistry.registerMany(shortcuts);
      this.cleanupCommands = this.shortcutsRegistry.registerCommands(commands);
    });

    this.destroyRef.onDestroy(() => {
      this.cleanupShortcuts?.();
      this.cleanupCommands?.();
    });
  }

  private trapTab(event: KeyboardEvent): void {
    const items = Array.from(this.sidebar()?.nativeElement.querySelectorAll<HTMLElement>(focusableSelector) ?? []);
    if (items.length === 0) {
      return;
    }
    const [first, last] = [items[0], items[items.length - 1]];
    const active = document.activeElement;
    if (event.shiftKey && (active === first || !items.includes(active as HTMLElement))) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && (active === last || !items.includes(active as HTMLElement))) {
      event.preventDefault();
      first.focus();
    }
  }

  private watchViewport(): void {
    if (typeof matchMedia !== 'function') {
      return;
    }
    const query = matchMedia(narrowQuery);
    this.narrow.set(query.matches);
    const listener = (event: { matches: boolean }) => {
      this.narrow.set(event.matches);
      if (!event.matches) {
        this.mobileNavOpen.set(false);
      }
    };
    query.addEventListener('change', listener);
    this.destroyRef.onDestroy(() => query.removeEventListener('change', listener));
  }

  private focusDestinationAfterNavigation(): void {
    let previousPath: string | null = null;
    effect(() => {
      const path = this.currentUrl().split(/[?#]/)[0];
      const changed = previousPath !== null && path !== previousPath;
      previousPath = path;
      if (changed) {
        untracked(() => this.focusContent());
      }
    });
  }

  private focusContent(): void {
    afterNextRender(() => {
      const region = this.content()?.nativeElement;
      if (!region) {
        return;
      }
      const heading = region.querySelector<HTMLElement>('h1');
      if (heading) {
        heading.tabIndex = -1;
        heading.focus();
      } else {
        region.focus();
      }
    }, { injector: this.injector });
  }
}
