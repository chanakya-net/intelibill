import { consoleIcon } from './console-icon';
import type { LucideIconData } from '@lucide/angular';
import {
  LucideAlertTriangle,
  LucideArrowLeftRight,
  LucideBan,
  LucideBell,
  LucideBuilding,
  LucideChartBar,
  LucideCircleCheck,
  LucideClock,
  LucideFileText,
  LucideHouse,
  LucideKeyRound,
  LucideMail,
  LucideMonitor,
  LucideRefreshCw,
  LucideSmartphone,
  LucideStore,
  LucideTag,
  LucideUndo2,
  LucideUsers,
  LucideWallet,
} from '@lucide/icons';

import { devicePermitReaders } from './features/accounts/device-permit-api.service';
import { accessAttentionReaders } from './features/attention/access-attention-api.service';

export interface ConsoleNavItem {
  readonly labelKey: string;
  readonly landingLabelKey?: string;
  readonly descriptionKey?: string;
  readonly route: string;
  readonly icon: LucideIconData;
  readonly exact?: boolean;
  readonly shortcut?: readonly string[];
  readonly warnTone?: boolean;
}

export interface ConsoleNavGroup {
  readonly id: string;
  readonly headingKey: string;
  readonly items: readonly ConsoleNavItem[];
}

const statusReaderGrants = ['support', 'billing', 'licensing-manager'] as const;

/**
 * Searchable destinations for the current grants. A link only reveals a page; each page and route guard still checks
 * its own capability, so a withdrawn grant removes the link and the page refuses on its own.
 */
export function consoleNavGroups(capabilities: readonly string[]): readonly ConsoleNavGroup[] {
  const has = (grant: string) => capabilities.includes(grant);
  const groups: ConsoleNavGroup[] = [
    {
      id: 'workspace',
      headingKey: 'console.groups.workspace',
      items: [
        {
          labelKey: 'console.nav.overview',
          route: '/',
          icon: consoleIcon(LucideHouse),
          exact: true,
          shortcut: ['Alt', 'Shift', 'H'],
        },
        {
          labelKey: 'console.nav.sessions',
          landingLabelKey: 'console.landing.deviceSessions',
          descriptionKey: 'console.landing.deviceSessionsDesc',
          route: '/security/sessions',
          icon: consoleIcon(LucideMonitor),
        },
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
    items.push({
      labelKey: 'registeredShops.heading',
      descriptionKey: 'console.landing.registeredShopsDesc',
      route: '/registered-shops',
      icon: consoleIcon(LucideStore),
    });
  }
  if (accessAttentionReaders.some(has)) {
    items.push({
      labelKey: 'accessAttention.navLabel',
      descriptionKey: 'console.landing.accessAttentionDesc',
      route: '/attention/access',
      icon: consoleIcon(LucideBell),
      shortcut: ['Alt', 'Shift', 'X'],
    });
  }
  if (statusReaderGrants.some(has)) {
    items.push({
      labelKey: 'console.nav.accounts',
      landingLabelKey: 'console.landing.accountStatus',
      descriptionKey: 'console.landing.accountStatusDesc',
      route: '/accounts',
      icon: consoleIcon(LucideBuilding),
      shortcut: ['Alt', 'Shift', 'A'],
    });
  } else if (devicePermitReaders.some(has)) {
    items.push({
      labelKey: 'console.nav.devicePermissions',
      descriptionKey: 'console.landing.devicePermitsDesc',
      route: '/accounts',
      icon: consoleIcon(LucideSmartphone),
      shortcut: ['Alt', 'Shift', 'A'],
    });
  }
  if (has('licensing-manager')) {
    items.push({
      labelKey: 'console.nav.coverageExceptions',
      landingLabelKey: 'console.landing.earlyReplacement',
      descriptionKey: 'console.landing.earlyReplacementDesc',
      route: '/coverage-exceptions',
      icon: consoleIcon(LucideArrowLeftRight),
    });
  }
  if (has('security-administrator') || has('support')) {
    items.push({
      labelKey: 'console.nav.restrictions',
      landingLabelKey: 'console.landing.restrictions',
      descriptionKey: 'console.landing.restrictionsDesc',
      route: '/restrictions',
      icon: consoleIcon(LucideBan),
      exact: true,
      warnTone: true,
    });
  }
  if (statusReaderGrants.some(has)) {
    items.push({
      labelKey: 'console.nav.reopening',
      landingLabelKey: 'console.landing.reopening',
      descriptionKey: 'console.landing.reopeningDesc',
      route: '/restrictions/reopening',
      icon: consoleIcon(LucideRefreshCw),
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
        descriptionKey: 'console.landing.financeAttentionDesc',
        route: '/attention/finance',
        icon: consoleIcon(LucideAlertTriangle),
        shortcut: ['Alt', 'Shift', 'F'],
      },
      {
        labelKey: 'console.nav.payments',
        landingLabelKey: 'console.landing.manualPayments',
        descriptionKey: 'console.landing.manualPaymentsDesc',
        route: '/payments',
        icon: consoleIcon(LucideWallet),
        exact: true,
        shortcut: ['Alt', 'Shift', 'P'],
      },
      {
        labelKey: 'console.nav.fundsReview',
        landingLabelKey: 'console.landing.reviewFunds',
        descriptionKey: 'console.landing.reviewFundsDesc',
        route: '/payments/review',
        icon: consoleIcon(LucideCircleCheck),
      },
      {
        labelKey: 'console.nav.documents',
        landingLabelKey: 'console.landing.accountingInvoices',
        descriptionKey: 'console.landing.accountingInvoicesDesc',
        route: '/payments/documents',
        icon: consoleIcon(LucideFileText),
      },
      {
        labelKey: 'console.nav.refunds',
        landingLabelKey: 'console.landing.refundRequests',
        descriptionKey: 'console.landing.refundRequestsDesc',
        route: '/payments/refunds',
        icon: consoleIcon(LucideUndo2),
      },
      {
        labelKey: 'moneyReport.navLabel',
        descriptionKey: 'console.landing.moneyReportDesc',
        route: '/reports/money',
        icon: consoleIcon(LucideChartBar),
        shortcut: ['Alt', 'Shift', 'R'],
      },
    );
  }
  if (has('licensing-manager')) {
    items.push({
      labelKey: 'console.nav.catalogue',
      landingLabelKey: 'console.landing.catalogueDrafts',
      descriptionKey: 'console.landing.catalogueDraftsDesc',
      route: '/catalogue',
      icon: consoleIcon(LucideTag),
      shortcut: ['Alt', 'Shift', 'C'],
    });
  }
  return items;
}

function governanceItems(has: (grant: string) => boolean): ConsoleNavItem[] {
  const candidates: [string, ConsoleNavItem][] = [
    [
      'admin.access.manage',
      {
        labelKey: 'console.nav.adminAccess',
        landingLabelKey: 'console.landing.manageAccess',
        descriptionKey: 'console.landing.manageAccessDesc',
        route: '/admin-users',
        icon: consoleIcon(LucideUsers),
        exact: true,
      },
    ],
    [
      'admin.invitations.manage',
      {
        labelKey: 'console.nav.invitations',
        landingLabelKey: 'console.landing.manageInvitations',
        descriptionKey: 'console.landing.manageInvitationsDesc',
        route: '/admin-users/invite',
        icon: consoleIcon(LucideMail),
      },
    ],
    [
      'admin.recovery.review',
      {
        labelKey: 'console.nav.recovery',
        landingLabelKey: 'console.landing.reviewRecovery',
        descriptionKey: 'console.landing.reviewRecoveryDesc',
        route: '/security/recovery',
        icon: consoleIcon(LucideKeyRound),
      },
    ],
    [
      'admin.audit.identity.read',
      {
        labelKey: 'console.nav.auditLog',
        landingLabelKey: 'console.landing.auditHistory',
        descriptionKey: 'console.landing.auditHistoryDesc',
        route: '/audit',
        icon: consoleIcon(LucideClock),
        shortcut: ['Alt', 'Shift', 'L'],
      },
    ],
  ];
  return candidates.filter(([grant]) => has(grant)).map(([, item]) => item);
}
