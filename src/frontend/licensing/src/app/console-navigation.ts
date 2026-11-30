import {
  LucideAlertTriangle,
  LucideBan,
  LucideBell,
  LucideBuilding,
  LucideChartBar,
  LucideCircleCheck,
  LucideClock,
  LucideHouse,
  LucideKeyRound,
  LucideMail,
  LucideMonitor,
  LucideRefreshCw,
  LucideSmartphone,
  LucideTag,
  LucideUsers,
  LucideWallet,
  type LucideIconData,
} from '@lucide/angular';

import { devicePermitReaders } from './features/accounts/device-permit-api.service';
import { accessAttentionReaders } from './features/attention/access-attention-api.service';

export interface ConsoleNavItem {
  readonly labelKey: string;
  readonly route: string;
  readonly icon: LucideIconData;
  readonly exact?: boolean;
  readonly shortcut?: readonly string[];
}

export interface ConsoleNavGroup {
  readonly id: string;
  readonly headingKey: string;
  readonly items: readonly ConsoleNavItem[];
}

const statusReaderGrants = ['support', 'billing', 'licensing-manager'] as const;

/**
 * Sidebar destinations for the current grants. A link only reveals a page; each page and route guard still checks
 * its own capability, so a withdrawn grant removes the link and the page refuses on its own.
 */
export function consoleNavGroups(capabilities: readonly string[]): readonly ConsoleNavGroup[] {
  const has = (grant: string) => capabilities.includes(grant);
  const groups: ConsoleNavGroup[] = [
    {
      id: 'workspace',
      headingKey: 'console.groups.workspace',
      items: [
        { labelKey: 'console.nav.overview', route: '/', icon: LucideHouse.icon, exact: true, shortcut: ['Alt', 'Shift', 'H'] },
        { labelKey: 'console.nav.sessions', route: '/security/sessions', icon: LucideMonitor.icon },
      ],
    },
  ];
  const sections: [string, ConsoleNavItem[]][] = [
    ['operations', operationsItems(has)],
    ['commercial', commercialItems(has)],
    ['governance', governanceItems(has)],
  ];
  for (const [id, items] of sections) {
    if (items.length) {
      groups.push({ id, headingKey: `console.groups.${id}`, items });
    }
  }
  return groups;
}

function operationsItems(has: (grant: string) => boolean): ConsoleNavItem[] {
  const items: ConsoleNavItem[] = [];
  if (has('shop-registrations.read')) {
    items.push({ labelKey: 'registeredShops.heading', route: '/registered-shops', icon: LucideBuilding.icon });
  }
  if (accessAttentionReaders.some(has)) {
    items.push({
      labelKey: 'accessAttention.navLabel',
      route: '/attention/access',
      icon: LucideBell.icon,
      shortcut: ['Alt', 'Shift', 'X'],
    });
  }
  if (statusReaderGrants.some(has)) {
    items.push({
      labelKey: 'console.nav.accounts',
      route: '/accounts',
      icon: LucideBuilding.icon,
      shortcut: ['Alt', 'Shift', 'A'],
    });
  } else if (devicePermitReaders.some(has)) {
    items.push({
      labelKey: 'console.nav.devicePermissions',
      route: '/accounts',
      icon: LucideSmartphone.icon,
      shortcut: ['Alt', 'Shift', 'A'],
    });
  }
  if (has('security-administrator') || has('support')) {
    items.push({
      labelKey: 'console.nav.restrictions',
      route: '/restrictions',
      icon: LucideBan.icon,
      exact: true,
    });
  }
  if (has('licensing-manager')) {
    items.push({
      labelKey: 'console.nav.reopening',
      route: '/restrictions/reopening',
      icon: LucideRefreshCw.icon,
    });
  }
  return items;
}

function commercialItems(has: (grant: string) => boolean): ConsoleNavItem[] {
  const items: ConsoleNavItem[] = [];
  if (has('billing')) {
    items.push(
      {
        labelKey: 'financeAttention.navLabel',
        route: '/attention/finance',
        icon: LucideAlertTriangle.icon,
        shortcut: ['Alt', 'Shift', 'F'],
      },
      {
        labelKey: 'console.nav.payments',
        route: '/payments',
        icon: LucideWallet.icon,
        exact: true,
        shortcut: ['Alt', 'Shift', 'P'],
      },
      {
        labelKey: 'console.nav.fundsReview',
        route: '/payments/review',
        icon: LucideCircleCheck.icon,
      },
      {
        labelKey: 'moneyReport.navLabel',
        route: '/reports/money',
        icon: LucideChartBar.icon,
        shortcut: ['Alt', 'Shift', 'R'],
      },
    );
  }
  if (has('licensing-manager')) {
    items.push({
      labelKey: 'console.nav.catalogue',
      route: '/catalogue',
      icon: LucideTag.icon,
      shortcut: ['Alt', 'Shift', 'C'],
    });
  }
  return items;
}

function governanceItems(has: (grant: string) => boolean): ConsoleNavItem[] {
  const candidates: [string, ConsoleNavItem][] = [
    ['admin.access.manage', { labelKey: 'console.nav.adminAccess', route: '/admin-users', icon: LucideUsers.icon, exact: true }],
    ['admin.invitations.manage', { labelKey: 'console.nav.invitations', route: '/admin-users/invite', icon: LucideMail.icon }],
    ['admin.recovery.review', { labelKey: 'console.nav.recovery', route: '/security/recovery', icon: LucideKeyRound.icon }],
    [
      'admin.audit.identity.read',
      { labelKey: 'console.nav.auditLog', route: '/audit', icon: LucideClock.icon, shortcut: ['Alt', 'Shift', 'L'] },
    ],
  ];
  return candidates.filter(([grant]) => has(grant)).map(([, item]) => item);
}
