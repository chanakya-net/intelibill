import {
  Component, ElementRef, Injector, Input, OnChanges, SimpleChanges, afterNextRender, effect, inject, signal, untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { MenuItem, MenuItemCommandEvent } from 'primeng/api';
import { DrawerModule } from 'primeng/drawer';
import { PanelMenuModule } from 'primeng/panelmenu';
import { filter } from 'rxjs';

import { ShellMenuService } from './shell-menu.service';

@Component({
  selector: 'app-mobile-nav',
  standalone: true,
  imports: [DrawerModule, PanelMenuModule, TranslocoPipe],
  templateUrl: './mobile-nav.component.html',
  styleUrl: './mobile-nav.component.scss',
})
export class MobileNavComponent implements OnChanges {
  private readonly menuService = inject(ShellMenuService);
  private readonly translocoService = inject(TranslocoService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly navigated = toSignal(inject(Router).events.pipe(filter(event => event instanceof NavigationEnd)));

  @Input() menuItems: MenuItem[] = [];
  @Input() profileMenuItems: MenuItem[] = [];
  @Input() profileInitials = 'U';
  @Input() profileDisplayName = '';

  readonly isDrawerVisible = signal(false);
  readonly panelMenuPt = this.menuService.panelMenuPt;
  drawerMenuItems: MenuItem[] = [];
  profileDrawerMenuItems: MenuItem[] = [];

  constructor() {
    // A destination opened by keyboard follows its router link without a menu command; close the modal drawer
    // after any completed navigation.
    effect(() => {
      if (this.navigated() && untracked(this.isDrawerVisible)) this.isDrawerVisible.set(false);
    });
    let wasOpen = false;
    effect(() => {
      const open = this.isDrawerVisible();
      if (wasOpen && !open) untracked(() => this.returnFocusToTrigger());
      wasOpen = open;
    });
  }

  /** When the drawer closes, focus goes back to the trigger that opened it instead of the page body. */
  private returnFocusToTrigger(): void {
    afterNextRender(() => {
      const active = document.activeElement;
      if (active && active !== document.body && !active.closest('.mobile-nav-drawer')) return;
      this.host.nativeElement.querySelector<HTMLElement>('.mobile-menu-trigger')?.focus();
    }, { injector: this.injector });
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['menuItems']) {
      this.drawerMenuItems = this.wrapMenuItems(this.menuItems);
    }

    if (changes['profileMenuItems'] || changes['profileDisplayName']) {
      const wrappedItems = this.wrapMenuItems(this.profileMenuItems);
      const profileName = this.profileDisplayName.trim() || this.translocoService.translate('shell.userFallback');
      const profileCaption = this.translocoService.translate('shell.profile');
      this.profileDrawerMenuItems = wrappedItems.length > 0
        ? [{
            label: `${profileName}\n${profileCaption}`,
            icon: 'pi pi-user',
            items: wrappedItems,
            expanded: false,
          }]
        : [];
    }
  }

  onToggleMobileMenu(): void {
    this.isDrawerVisible.update((open) => !open);
  }

  onDrawerVisibleChange(visible: boolean): void {
    this.isDrawerVisible.set(visible);
  }

  private wrapMenuItems(items: MenuItem[]): MenuItem[] {
    return items.map((item) => {
      const childItems = item.items?.length ? this.wrapMenuItems(item.items) : undefined;
      const hasChildren = !!childItems?.length;

      return {
        ...item,
        items: childItems,
        command: hasChildren ? item.command : this.wrapLeafCommand(item.command),
      };
    });
  }

  private wrapLeafCommand(original?: MenuItem['command']): MenuItem['command'] {
    if (!original) {
      return () => this.isDrawerVisible.set(false);
    }

    return (event: MenuItemCommandEvent) => {
      original(event);
      this.isDrawerVisible.set(false);
    };
  }
}
