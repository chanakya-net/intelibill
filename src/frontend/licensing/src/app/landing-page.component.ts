import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { SESSION_PORT } from '@intelibill/api';
import { IbButtonDirective, IbKbdComponent, IbTagComponent } from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowRight, LucideClock, LucideDynamicIcon, LucideMonitor, LucideShield } from '@lucide/angular';

import { type ConsoleNavItem, consoleNavGroups } from './console-navigation';
import { WorkspaceHeaderComponent } from './core/ui/workspace-header.component';
import { type WorkspaceTabItem, WorkspaceTabsComponent } from './core/ui/workspace-tabs.component';
import { adminGrants, type AdminGrant } from './features/admin-users/admin-capabilities-api.service';
import { AdminSessionService } from './features/auth/admin-session.service';

const priorityRoutes = [
  '/accounts',
  '/attention/finance',
  '/attention/access',
  '/registered-shops',
  '/payments',
  '/reports/money',
  '/catalogue',
] as const;

const maxStartHereItems = 6;

const areaPurposeKeys: Record<string, string> = {
  operations: 'console.landing.tabPurposeOperations',
  commercial: 'console.landing.tabPurposeCommercial',
  governance: 'console.landing.tabPurposeGovernance',
};

@Component({
  selector: 'adm-landing-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbKbdComponent,
    IbTagComponent,
    LucideArrowRight,
    LucideClock,
    LucideDynamicIcon,
    LucideMonitor,
    LucideShield,
    RouterLink,
    TranslocoPipe,
    WorkspaceHeaderComponent,
    WorkspaceTabsComponent,
  ],
  templateUrl: './landing-page.component.html',
  styleUrl: './landing-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPageComponent {
  private readonly session = inject(SESSION_PORT);
  private readonly admin = inject(AdminSessionService);
  private readonly transloco = inject(TranslocoService);
  private readonly translationLoaded = toSignal(this.transloco.selectTranslation());
  private readonly destroy = inject(DestroyRef);

  protected readonly authenticated = computed(() => this.session.state() === 'authenticated');
  protected readonly notice = this.admin.notice;
  protected readonly capabilities = this.session.capabilities;
  private readonly selectedTab = signal<string | null>(null);

  private readonly navGroups = computed(() => consoleNavGroups(this.capabilities()));

  private readonly domainGroups = computed(() =>
    this.navGroups().filter((group) => group.id !== 'workspace' && group.items.length > 0),
  );

  protected readonly startHereItems = computed<readonly ConsoleNavItem[]>(() => {
    const domainItems = this.domainGroups().flatMap((group) => group.items);
    const workspaceItems = this.navGroups()
      .filter((group) => group.id === 'workspace')
      .flatMap((group) => group.items)
      .filter((item) => item.route !== '/');
    const orderedItems = [...domainItems, ...workspaceItems];
    const byRoute = new Map(orderedItems.map((item) => [item.route, item]));
    const picked: ConsoleNavItem[] = [];
    for (const route of priorityRoutes) {
      const match = byRoute.get(route);
      if (match && picked.length < maxStartHereItems) {
        picked.push(match);
      }
    }
    if (picked.length < 5) {
      const seen = new Set(picked.map((item) => item.route));
      for (const item of orderedItems) {
        if (!seen.has(item.route) && picked.length < 5) {
          picked.push(item);
          seen.add(item.route);
        }
      }
    }
    return picked;
  });

  protected readonly primaryCta = computed<ConsoleNavItem | null>(() => this.startHereItems()[0] ?? null);

  protected readonly exploreTabs = computed<readonly WorkspaceTabItem[]>(() => {
    const loaded = this.translationLoaded();
    const tr = (key: string) => (loaded ? this.transloco.translate(key) : '');
    const tabs: WorkspaceTabItem[] = this.domainGroups().map((group) => ({
      id: group.id,
      label: tr(group.headingKey),
      purpose: tr(areaPurposeKeys[group.id] ?? 'console.landing.exploreSub'),
      count: group.items.length,
    }));
    tabs.push({
      id: 'access',
      label: tr('console.landing.tabAccess'),
      purpose: tr('console.landing.tabPurposeAccess'),
      count: this.capabilities().length,
    });
    return tabs;
  });

  protected readonly activeTabId = computed<string>(() => {
    const tabs = this.exploreTabs();
    const chosen = this.selectedTab();
    if (chosen && tabs.some((tab) => tab.id === chosen)) {
      return chosen;
    }
    return tabs[0]?.id ?? 'access';
  });

  protected readonly activeAreaItems = computed<readonly ConsoleNavItem[]>(() => {
    const tab = this.activeTabId();
    if (tab === 'access') {
      return [];
    }
    return this.domainGroups().find((group) => group.id === tab)?.items ?? [];
  });

  protected readonly grantSummaryKey = computed(() => {
    const count = this.capabilities().length;
    return count === 0 ? 'console.shell.noGrants' : count === 1 ? 'console.shell.oneGrant' : 'console.shell.grantCount';
  });

  protected selectExploreTab(tabId: string): void {
    this.selectedTab.set(tabId);
  }

  protected capabilityLabel(capability: string): string {
    return adminGrants[capability as AdminGrant] ?? capability;
  }

  /** A user action, so renewing here counts as activity; nothing renews in the background. */
  protected resume(): void {
    this.admin.check(true).pipe(takeUntilDestroyed(this.destroy)).subscribe();
  }
}
