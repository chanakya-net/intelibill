import {
  ChangeDetectionStrategy, Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, signal,
  untracked, viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { FormSectionStylesComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonDirective } from 'primeng/button';
import { filter, map, startWith } from 'rxjs';
import { injectAdminLanguage } from './core/i18n/admin-languages';
import { consoleNavGroups } from './console-navigation';
import { AdminSessionService } from './features/auth/admin-session.service';

const narrowQuery = '(max-width: 960px)';
const focusableSelector = 'a[href], button:not([disabled]), select, input, [tabindex]:not([tabindex="-1"])';

@Component({
  selector: 'adm-root',
  imports: [ButtonDirective, FormSectionStylesComponent, RouterLink, RouterLinkActive, RouterOutlet, TranslocoPipe],
  styleUrl: './app.css',
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  protected readonly session = inject(AdminSessionService);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly language = injectAdminLanguage();
  private readonly sidebar = viewChild<ElementRef<HTMLElement>>('sidebar');
  private readonly drawerClose = viewChild<ElementRef<HTMLButtonElement>>('drawerClose');
  private readonly menuToggle = viewChild<ElementRef<HTMLButtonElement>>('menuToggle');
  private readonly content = viewChild<ElementRef<HTMLElement>>('content');
  protected readonly mobileNavOpen = signal(false);
  protected readonly narrow = signal(false);
  /** Below the drawer breakpoint a closed drawer is inert, so its off-screen links leave the tab order. */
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
    if (this.session.state() !== 'authenticated') return false;
    return !this.currentUrl().startsWith('/auth/');
  });

  protected readonly grantCount = computed(() => this.session.capabilities().length);
  protected readonly grantSummaryKey = computed(() => {
    const count = this.grantCount();
    return count === 0 ? 'console.shell.noGrants' : count === 1 ? 'console.shell.oneGrant' : 'console.shell.grantCount';
  });

  protected readonly navGroups = computed(() => consoleNavGroups(this.session.capabilities()));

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
      if (typeof document !== 'undefined') document.documentElement.lang = this.language();
    });
    this.watchViewport();
    this.focusDestinationAfterNavigation();
  }

  protected toggleMobileNav() {
    if (this.mobileNavOpen()) {
      this.closeMobileNav(true);
      return;
    }
    this.mobileNavOpen.set(true);
    afterNextRender(() => {
      // Opening moves focus into the drawer unless something inside it was already focused.
      if (!this.sidebar()?.nativeElement.contains(document.activeElement)) this.drawerClose()?.nativeElement.focus();
    }, { injector: this.injector });
  }

  /** Closing by the user (Escape, close button, backdrop) returns focus to the control that opened the drawer. */
  protected closeMobileNav(restoreFocus = false) {
    const wasModal = this.drawerModal();
    this.mobileNavOpen.set(false);
    if (restoreFocus && wasModal) {
      afterNextRender(() => this.menuToggle()?.nativeElement.focus(), { injector: this.injector });
    }
  }

  protected onNavigate() {
    if (!this.drawerModal()) return;
    this.mobileNavOpen.set(false);
    this.focusContent();
  }

  protected onDrawerKeydown(event: KeyboardEvent) {
    if (!this.drawerModal()) return;
    if (event.key === 'Escape') {
      event.preventDefault();
      this.closeMobileNav(true);
    } else if (event.key === 'Tab') {
      this.trapTab(event);
    }
  }

  private trapTab(event: KeyboardEvent) {
    const items = Array.from(this.sidebar()?.nativeElement.querySelectorAll<HTMLElement>(focusableSelector) ?? []);
    if (items.length === 0) return;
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

  private watchViewport() {
    if (typeof matchMedia !== 'function') return;
    const query = matchMedia(narrowQuery);
    this.narrow.set(query.matches);
    const listener = (event: { matches: boolean }) => {
      this.narrow.set(event.matches);
      if (!event.matches) this.mobileNavOpen.set(false);
    };
    query.addEventListener('change', listener);
    inject(DestroyRef).onDestroy(() => query.removeEventListener('change', listener));
  }

  /** After a route change, focus the new page's heading (or the labelled content region) once it has rendered. */
  private focusDestinationAfterNavigation() {
    let previousPath: string | null = null;
    effect(() => {
      const path = this.currentUrl().split(/[?#]/)[0];
      const changed = previousPath !== null && path !== previousPath;
      previousPath = path;
      if (changed) untracked(() => this.focusContent());
    });
  }

  private focusContent() {
    afterNextRender(() => {
      const region = this.content()?.nativeElement;
      if (!region) return;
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
