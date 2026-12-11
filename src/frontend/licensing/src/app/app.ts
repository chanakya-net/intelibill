import { NgTemplateOutlet } from '@angular/common';
import type { ElementRef } from '@angular/core';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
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
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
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
} from '@intelibill/ui/shell';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideDynamicIcon,
  LucideLogOut,
  LucideSearch,
  LucideX,
} from '@lucide/angular';
import { Globe, Keyboard, Menu, PanelLeftClose, PanelLeftOpen } from '@lucide/icons';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';
import { BrnSheet, BrnSheetClose, BrnSheetContent, BrnSheetOverlay, BrnSheetTitle } from '@spartan-ng/brain/sheet';
import { filter, map, startWith } from 'rxjs';

import { consoleIcon } from './console-icon';
import { consoleNavGroups } from './console-navigation';
import { consoleWorkspaces, workspaceAccount } from './console-workspaces';
import { WorkspaceNavigationComponent } from './core/ui/workspace-navigation.component';
import { ADMIN_NOTIFICATION_LANGUAGES, injectAdminLanguage } from './core/i18n/admin-languages';
import {
  buildConsoleCommands,
  buildConsoleShortcuts,
  readSidebarCollapsed,
  writeSidebarCollapsed,
} from './core/ui/console-shortcuts';
import { SidebarProfilePopoverComponent } from './core/ui/sidebar-profile-popover.component';
import { AdminSessionService } from './features/auth/admin-session.service';

const narrowQuery = '(max-width: 960px)';

@Component({
  selector: 'adm-root',
  standalone: true,
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    BrnSheet,
    BrnSheetClose,
    BrnSheetContent,
    BrnSheetOverlay,
    BrnSheetTitle,
    FormSectionStylesComponent,
    IbButtonDirective,
    IbCommandPaletteComponent,
    IbConfirmHostComponent,
    IbKbdComponent,
    IbShortcutsDialogComponent,
    IbThemeToggleComponent,
    IbToastHostComponent,
    LucideDynamicIcon,
    LucideLogOut,
    LucideSearch,
    LucideX,
    NgTemplateOutlet,
    RouterLink,
    RouterOutlet,
    WorkspaceNavigationComponent,
    SidebarProfilePopoverComponent,
    TranslocoPipe,
  ],
  styleUrl: './app.css',
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  protected readonly icons = {
    globe: consoleIcon(Globe),
    keyboard: consoleIcon(Keyboard),
    menu: consoleIcon(Menu),
    panelLeftClose: consoleIcon(PanelLeftClose),
    panelLeftOpen: consoleIcon(PanelLeftOpen),
  };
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

  private readonly content = viewChild<ElementRef<HTMLElement>>('content');

  protected readonly mobileNavOpen = signal(false);
  protected readonly langMenuOpen = signal(false);
  protected readonly narrow = signal(false);
  protected readonly sidebarCollapsed = signal(readSidebarCollapsed());
  protected readonly activeLanguageLabel = computed(() => {
    const code = this.language();
    return this.languages.find((item) => item.code === code)?.label ?? code;
  });

  private navigatingFromSheet = false;

  protected readonly currentUrl = toSignal(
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
  protected readonly workspaces = computed(() =>
    consoleWorkspaces(this.navGroups(), workspaceAccount(this.router.parseUrl(this.currentUrl()))),
  );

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
      this.langMenuOpen.set(false);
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

  protected toggleSidebarCollapsed(): void {
    const next = !this.sidebarCollapsed();
    this.sidebarCollapsed.set(next);
    writeSidebarCollapsed(next);
  }

  protected openSessions(): void {
    void this.router.navigateByUrl('/security/sessions');
  }

  protected onLangMenuStateChanged(state: 'open' | 'closed'): void {
    this.langMenuOpen.set(state === 'open');
  }

  protected selectLanguage(code: string): void {
    this.langMenuOpen.set(false);
    this.transloco.setActiveLang(code);
  }

  protected toggleMobileNav(): void {
    this.mobileNavOpen.update((open) => !open);
  }

  protected onMobileNavStateChanged(state: 'open' | 'closed'): void {
    this.mobileNavOpen.set(state === 'open');
  }

  protected onMobileNavClosed(): void {
    this.mobileNavOpen.set(false);
    if (this.navigatingFromSheet) {
      this.navigatingFromSheet = false;
      this.focusContent();
    }
  }

  protected onNavigate(): void {
    if (!this.mobileNavOpen()) {
      return;
    }
    this.navigatingFromSheet = true;
    this.mobileNavOpen.set(false);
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
      const deps = {
        groups,
        router: this.router,
        shortcuts: this.shortcutsRegistry,
        theme: this.theme,
        transloco: this.transloco,
      };
      this.cleanupShortcuts = this.shortcutsRegistry.registerMany(buildConsoleShortcuts(deps));
      this.cleanupCommands = this.shortcutsRegistry.registerCommands(buildConsoleCommands(deps));
    });

    this.destroyRef.onDestroy(() => {
      this.cleanupShortcuts?.();
      this.cleanupCommands?.();
    });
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
