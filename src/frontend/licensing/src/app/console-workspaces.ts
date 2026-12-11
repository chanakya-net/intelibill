import { consoleIcon } from './console-icon';
import type { UrlTree } from '@angular/router';
import { LucideArrowLeftRight, LucideClock } from '@lucide/icons';

import type { ConsoleNavGroup, ConsoleNavItem } from './console-navigation';

import { accountUuidPattern } from './features/accounts/linked-attention-link';

export interface WorkspaceDestination extends ConsoleNavItem {
  readonly queryParams?: { account: string };
}

export interface ConsoleWorkspace {
  readonly id: string;
  readonly labelKey: string;
  readonly home: ConsoleNavItem;
  readonly children: readonly WorkspaceDestination[];
  readonly paths: readonly string[];
}

const definitions = [
  { id: 'queue', labelKey: 'console.workspaces.queue', routes: ['/attention/finance', '/attention/access'], paths: ['/attention'] },
  {
    id: 'accounts', labelKey: 'console.nav.accounts',
    routes: ['/accounts', '/registered-shops', '/coverage-exceptions', '/restrictions', '/restrictions/reopening'],
    paths: ['/accounts', '/registered-shops', '/coverage-exceptions', '/restrictions'],
  },
  { id: 'billing', labelKey: 'console.workspaces.billing', routes: ['/payments'], paths: ['/payments', '/reports/money'] },
  { id: 'catalogue', labelKey: 'console.nav.catalogue', routes: ['/catalogue'], paths: ['/catalogue'] },
  {
    id: 'administration', labelKey: 'console.workspaces.administration',
    routes: ['/admin-users', '/admin-users/invite', '/security/recovery', '/audit', '/security/sessions'],
    paths: ['/admin-users', '/security', '/audit'],
  },
] as const;

/** Use the current route's explicit account only. A fresh workspace never inherits a previous operator's account. */
export function workspaceAccount(url: UrlTree): string | undefined {
  const segments = url.root.children['primary']?.segments ?? [];
  const routeAccount = segments[0]?.path === 'accounts' ? segments[1]?.path : undefined;
  const id = routeAccount ?? url.queryParamMap.get('account');
  return id && accountUuidPattern.test(id) ? id : undefined;
}

function accountPages(entries: readonly ConsoleNavItem[], account?: string): readonly WorkspaceDestination[] {
  return entries.flatMap((entry): WorkspaceDestination[] => {
    const page = { ...entry, labelKey: entry.route === '/accounts' ? entry.landingLabelKey ?? entry.labelKey : entry.labelKey };
    if (!account || entry.route === '/registered-shops') return [page];
    const scoped = { ...page, queryParams: { account } };
    if (entry.route === '/accounts') {
      return [scoped, { labelKey: 'reporting.title', icon: consoleIcon(LucideClock), route: `/accounts/${account}/timeline` }];
    }
    if (entry.route === '/coverage-exceptions') {
      return [scoped, {
        labelKey: 'resolution.coverageTabs.transfers', icon: consoleIcon(LucideArrowLeftRight),
        route: `/accounts/${account}/coverage-transfers`,
      }];
    }
    return [scoped];
  });
}

/** Choose each workspace's first permitted entry from the same route inventory used by search and shortcuts. */
export function consoleWorkspaces(groups: readonly ConsoleNavGroup[], account?: string): readonly ConsoleWorkspace[] {
  const available = new Map(groups.flatMap(group => group.items.map(item => [item.route, item] as const)));
  return definitions.flatMap(definition => {
    const entries = definition.routes.map(route => available.get(route)).filter(item => item !== undefined);
    const home = entries[0];
    if (!home) return [];
    const personal = home.route === '/security/sessions';
    return [{
      id: definition.id,
      labelKey: personal ? 'console.shell.mySessions' : definition.labelKey,
      home,
      children: definition.id === 'accounts' ? accountPages(entries, account) : [],
      paths: personal ? [home.route] : definition.paths,
    }];
  });
}
