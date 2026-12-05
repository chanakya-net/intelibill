import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  ViewEncapsulation,
  afterNextRender,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { NavigationEnd, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { IbThemeToggleComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideDynamicIcon,
  LucideEllipsis,
  LucideLayoutDashboard,
  LucideMenu,
  LucidePackage,
  LucidePlus,
  LucideX,
} from '@lucide/angular';
import {
  BrnSheet,
  BrnSheetClose,
  BrnSheetContent,
  BrnSheetOverlay,
  BrnSheetTitle,
} from '@spartan-ng/brain/sheet';
import { filter } from 'rxjs';

import {
  NATIVE_LANGUAGE_NAMES,
  SUPPORTED_LANGUAGES,
  type SupportedLanguage,
} from '../i18n/language.constants';
import { SidebarNavComponent } from './sidebar-nav.component';
import type { ShellNavGroup, ShellProfileAction } from './shell-menu.service';

@Component({
  selector: 'app-mobile-nav',
  standalone: true,
  imports: [
    BrnSheet,
    BrnSheetClose,
    BrnSheetContent,
    BrnSheetOverlay,
    BrnSheetTitle,
    FormsModule,
    IbThemeToggleComponent,
    SidebarNavComponent,
    LucideDynamicIcon,
    LucideEllipsis,
    LucideLayoutDashboard,
    LucideMenu,
    LucidePackage,
    LucidePlus,
    LucideX,
    RouterLink,
    RouterLinkActive,
    TranslocoPipe,
  ],
  templateUrl: './mobile-nav.component.html',
  styleUrl: './mobile-nav.component.scss',
  encapsulation: ViewEncapsulation.None,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MobileNavComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly navigated = toSignal(inject(Router).events.pipe(filter((event) => event instanceof NavigationEnd)));

  readonly navGroups = input<readonly ShellNavGroup[]>([]);
  readonly profileActions = input<readonly ShellProfileAction[]>([]);
  readonly profileInitials = input('U');
  readonly profileDisplayName = input('');
  readonly canCreateSale = input(true);
  readonly currentLanguage = input<string>('en-IN');

  readonly languageSelected = output<SupportedLanguage>();

  readonly isDrawerVisible = signal(false);
  private lastOpener: HTMLElement | null = null;
  readonly languages = SUPPORTED_LANGUAGES.map((code) => ({
    code,
    label: NATIVE_LANGUAGE_NAMES[code] ?? code,
  }));

  constructor() {
    effect(() => {
      if (this.navigated() && untracked(this.isDrawerVisible)) {
        this.isDrawerVisible.set(false);
      }
    });
    let wasOpen = false;
    effect(() => {
      const open = this.isDrawerVisible();
      if (wasOpen && !open) {
        untracked(() => this.returnFocusToTrigger());
      }
      wasOpen = open;
    });
  }

  onToggleMobileMenu(opener?: HTMLElement | null): void {
    const nextOpen = !this.isDrawerVisible();
    if (nextOpen) {
      this.lastOpener = opener ?? null;
    }
    this.isDrawerVisible.set(nextOpen);
  }

  onDrawerVisibleChange(visible: boolean): void {
    this.isDrawerVisible.set(visible);
  }

  onProfileAction(action: ShellProfileAction): void {
    this.isDrawerVisible.set(false);
    action.run();
  }

  onLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.languageSelected.emit(select.value as SupportedLanguage);
  }

  onSheetClosed(): void {
    if (this.isDrawerVisible()) {
      this.isDrawerVisible.set(false);
    }
    this.returnFocusToTrigger();
  }

  private returnFocusToTrigger(): void {
    afterNextRender(() => {
      const active = document.activeElement;
      if (active && active !== document.body && !active.closest('.mobile-nav-drawer, .ib-sheet-pane')) {
        return;
      }
      const target = this.lastOpener?.isConnected
        ? this.lastOpener
        : this.host.nativeElement.querySelector<HTMLElement>('.mobile-menu-trigger');
      target?.focus();
    }, { injector: this.injector });
  }
}
