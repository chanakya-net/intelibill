import { devicePermitReaders } from './features/accounts/device-permit-api.service';
import { accessAttentionReaders } from './features/attention/access-attention-api.service';

export interface ConsoleNavItem {
  /** Transloco key of the localized label. */
  readonly labelKey: string;
  readonly route: string;
  readonly icon: string;
  readonly exact?: boolean;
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
  const groups: ConsoleNavGroup[] = [{ id: 'workspace', headingKey: 'console.groups.workspace', items: [
    { labelKey: 'console.nav.overview', route: '/', icon: 'pi-home', exact: true },
    { labelKey: 'console.nav.sessions', route: '/security/sessions', icon: 'pi-desktop' },
  ] }];
  const sections: [string, ConsoleNavItem[]][] = [
    ['operations', operationsItems(has)], ['commercial', commercialItems(has)], ['governance', governanceItems(has)],
  ];
  for (const [id, items] of sections) {
    if (items.length) groups.push({ id, headingKey: `console.groups.${id}`, items });
  }
  return groups;
}

function operationsItems(has: (grant: string) => boolean): ConsoleNavItem[] {
  const items: ConsoleNavItem[] = [];
  if (accessAttentionReaders.some(has)) {
    items.push({ labelKey: 'accessAttention.navLabel', route: '/attention/access', icon: 'pi-bell' });
  }
  if (statusReaderGrants.some(has)) {
    items.push({ labelKey: 'console.nav.accounts', route: '/accounts', icon: 'pi-building' });
  } else if (devicePermitReaders.some(has)) {
    items.push({ labelKey: 'console.nav.devicePermissions', route: '/accounts', icon: 'pi-mobile' });
  }
  if (has('security-administrator') || has('support')) {
    items.push({ labelKey: 'console.nav.restrictions', route: '/restrictions', icon: 'pi-ban', exact: true });
  }
  if (has('licensing-manager')) {
    items.push({ labelKey: 'console.nav.reopening', route: '/restrictions/reopening', icon: 'pi-refresh' });
  }
  return items;
}

function commercialItems(has: (grant: string) => boolean): ConsoleNavItem[] {
  const items: ConsoleNavItem[] = [];
  if (has('billing')) {
    items.push(
      { labelKey: 'financeAttention.navLabel', route: '/attention/finance', icon: 'pi-exclamation-triangle' },
      { labelKey: 'console.nav.payments', route: '/payments', icon: 'pi-wallet', exact: true },
      { labelKey: 'console.nav.fundsReview', route: '/payments/review', icon: 'pi-check-circle' },
      { labelKey: 'moneyReport.navLabel', route: '/reports/money', icon: 'pi-chart-bar' },
    );
  }
  if (has('licensing-manager')) {
    items.push({ labelKey: 'console.nav.catalogue', route: '/catalogue', icon: 'pi-tags' });
  }
  return items;
}

function governanceItems(has: (grant: string) => boolean): ConsoleNavItem[] {
  const candidates: [string, ConsoleNavItem][] = [
    ['admin.access.manage', { labelKey: 'console.nav.adminAccess', route: '/admin-users', icon: 'pi-users', exact: true }],
    ['admin.invitations.manage', { labelKey: 'console.nav.invitations', route: '/admin-users/invite', icon: 'pi-envelope' }],
    ['admin.recovery.review', { labelKey: 'console.nav.recovery', route: '/security/recovery', icon: 'pi-key' }],
    ['admin.audit.identity.read', { labelKey: 'console.nav.auditLog', route: '/audit', icon: 'pi-history' }],
  ];
  return candidates.filter(([grant]) => has(grant)).map(([, item]) => item);
}
