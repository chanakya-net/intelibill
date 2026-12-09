import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { IbButtonDirective, IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideChevronDown,
  LucideDynamicIcon,
  LucidePackage,
  LucideReceiptIndianRupee,
  LucideStore,
  LucideTruck,
  LucideWallet,
  type LucideIconData,
} from '@lucide/angular';
import { BrnCollapsible, BrnCollapsibleContent, BrnCollapsibleTrigger } from '@spartan-ng/brain/collapsible';
import { filter } from 'rxjs';

import type { ShellNavGroup } from './shell-menu.service';

const GROUP_ICONS = new Map<string, LucideIconData>([
  ['sales', LucideReceiptIndianRupee.icon],
  ['inventory', LucidePackage.icon],
  ['purchasing', LucideTruck.icon],
  ['finance', LucideWallet.icon],
  ['shop-settings', LucideStore.icon],
]);
const OPEN_GROUPS_STORAGE_KEY = 'intelibill.sidebar.openGroups.v2';
const LEGACY_OPEN_GROUPS_STORAGE_KEY = 'intelibill.sidebar.openGroups.v1';
const LEGACY_GROUP_IDS = new Map([
  ['stock-supply', ['inventory', 'purchasing']],
  ['money-accounts', ['finance']],
  ['store', ['shop-settings']],
]);

@Component({
  selector: 'app-sidebar-nav',
  standalone: true,
  imports: [
    BrnCollapsible,
    BrnCollapsibleContent,
    BrnCollapsibleTrigger,
    RouterLink,
    RouterLinkActive,
    IbButtonDirective,
    IbKbdComponent,
    LucideChevronDown,
    LucideDynamicIcon,
    TranslocoPipe,
  ],
  templateUrl: './sidebar-nav.component.html',
  styleUrl: './sidebar-nav.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SidebarNavComponent {
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  readonly navGroups = input<readonly ShellNavGroup[]>([]);
  readonly collapsed = input(false);
  readonly idPrefix = input('ib-nav');
  readonly linkActivated = output<void>();
  readonly expandRequested = output<void>();
  readonly groupIcons = GROUP_ICONS;

  private readonly openGroups = signal<ReadonlySet<string>>(this.readSavedGroups());
  private readonly activeUrl = signal(this.router.url);

  readonly activeGroupId = computed(() => {
    const url = this.activeUrl().split(/[?#]/)[0];
    return this.navGroups().find((group) => group.items.some((item) =>
      url === item.route || (!item.exact && url.startsWith(`${item.route}/`)),
    ))?.id;
  });

  hasGroupBadge(group: ShellNavGroup): boolean {
    return group.items.some((item) => item.badgeDot);
  }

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
      this.activeUrl();
      const groupId = this.activeGroupId();
      if (groupId && !untracked(this.openGroups).has(groupId)) {
        this.openGroups.update((current) => new Set([...current, groupId]));
      }
    });
  }

  isGroupExpanded(groupId: string): boolean {
    return !this.collapsed() && this.openGroups().has(groupId);
  }

  setGroupExpanded(groupId: string, expanded: boolean): void {
    const current = this.openGroups();
    const next = new Set(current);
    if (expanded) {
      next.add(groupId);
    } else {
      next.delete(groupId);
    }
    this.openGroups.set(next);
    this.persistGroups(next);
    if (expanded && this.collapsed()) {
      this.expandRequested.emit();
    }
  }

  private readSavedGroups(): ReadonlySet<string> {
    try {
      const storage = globalThis.localStorage;
      const raw = storage?.getItem(OPEN_GROUPS_STORAGE_KEY);
      const parsed: unknown = JSON.parse(raw ?? 'null');
      if (Array.isArray(parsed)) {
        return new Set(parsed.filter((id): id is string => typeof id === 'string' && GROUP_ICONS.has(id)));
      }
      const legacy: unknown = JSON.parse(storage?.getItem(LEGACY_OPEN_GROUPS_STORAGE_KEY) ?? 'null');
      if (Array.isArray(legacy)) {
        return new Set(['sales', ...legacy.flatMap((id) => LEGACY_GROUP_IDS.get(id) ?? [])]);
      }
    } catch {
      // Ignore storage access errors in restricted browsers.
    }
    return new Set(['sales']);
  }

  private persistGroups(groups: ReadonlySet<string>): void {
    try {
      globalThis.localStorage?.setItem(OPEN_GROUPS_STORAGE_KEY, JSON.stringify([...groups]));
    } catch {
      // Ignore storage access errors in restricted browsers.
    }
  }
}
