import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideChevronDown, LucideDynamicIcon } from '@lucide/angular';
import { filter } from 'rxjs';

import type { ShellNavGroup } from './shell-menu.service';

const COLLAPSIBLE_GROUP_IDS = new Set(['stock-supply', 'money-accounts', 'store']);
const OPEN_GROUPS_STORAGE_KEY = 'intelibill.sidebar.openGroups.v1';

@Component({
  selector: 'app-sidebar-nav',
  standalone: true,
  imports: [RouterLink, RouterLinkActive, IbKbdComponent, LucideChevronDown, LucideDynamicIcon, TranslocoPipe],
  templateUrl: './sidebar-nav.component.html',
  styleUrl: './sidebar-nav.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SidebarNavComponent {
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  readonly navGroups = input<readonly ShellNavGroup[]>([]);
  readonly collapsed = input(false);

  private readonly openGroups = signal<ReadonlySet<string>>(this.readSavedGroups());
  private readonly activeUrl = signal(this.router.url);

  constructor() {
    this.router.events
      .pipe(
        filter((event): event is NavigationEnd => event instanceof NavigationEnd),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((event) => {
        this.activeUrl.set(event.urlAfterRedirects);
      });

    effect(() => {
      const url = this.activeUrl().split(/[?#]/)[0];
      const groups = this.navGroups();
      const matchingGroup = groups.find(
        (group) =>
          COLLAPSIBLE_GROUP_IDS.has(group.id) &&
          group.items.some((item) =>
            item.exact ? url === item.route : url === item.route || url.startsWith(`${item.route}/`),
          ),
      );
      if (matchingGroup && !this.openGroups().has(matchingGroup.id)) {
        this.openGroups.update((current) => new Set([...current, matchingGroup.id]));
      }
    });
  }

  isCollapsible(groupId: string): boolean {
    return COLLAPSIBLE_GROUP_IDS.has(groupId);
  }

  isGroupExpanded(groupId: string): boolean {
    if (!COLLAPSIBLE_GROUP_IDS.has(groupId) || this.collapsed()) {
      return true;
    }
    return this.openGroups().has(groupId);
  }

  toggleGroup(groupId: string): void {
    if (!COLLAPSIBLE_GROUP_IDS.has(groupId)) {
      return;
    }
    const next = new Set(this.openGroups());
    if (next.has(groupId)) {
      next.delete(groupId);
    } else {
      next.add(groupId);
    }
    this.openGroups.set(next);
    this.persistGroups(next);
  }

  private readSavedGroups(): ReadonlySet<string> {
    try {
      const raw = globalThis.localStorage?.getItem(OPEN_GROUPS_STORAGE_KEY);
      if (!raw) {
        return new Set();
      }
      const parsed = JSON.parse(raw);
      if (Array.isArray(parsed)) {
        return new Set(parsed.filter((id): id is string => typeof id === 'string' && COLLAPSIBLE_GROUP_IDS.has(id)));
      }
    } catch {
      // Ignore storage access errors in restricted browsers.
    }
    return new Set();
  }

  private persistGroups(groups: ReadonlySet<string>): void {
    try {
      globalThis.localStorage?.setItem(OPEN_GROUPS_STORAGE_KEY, JSON.stringify([...groups]));
    } catch {
      // Ignore storage access errors in restricted browsers.
    }
  }
}
