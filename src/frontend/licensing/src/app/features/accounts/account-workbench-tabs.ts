import { TranslocoService } from '@jsverse/transloco';
import type { WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';
import type { LinkedFocus } from './linked-attention-link';

export type AccountTabId = 'overview' | 'timeline' | 'devices' | 'grants' | 'coverage' | 'restrictions';

const validTabs = new Set<AccountTabId>(['overview', 'timeline', 'devices', 'grants', 'coverage', 'restrictions']);

export function isAccountTabId(value: string | null | undefined): value is AccountTabId {
  return !!value && validTabs.has(value as AccountTabId);
}

export interface AccountTabPermissions {
  readonly mayRead: boolean;
  readonly mayReadDevicePermits: boolean;
  readonly mayGrant: boolean;
  readonly mayRestrictions: boolean;
}

export function buildAccountTabs(
  transloco: TranslocoService,
  perms: AccountTabPermissions,
): readonly WorkspaceTabItem[] {
  const t = (key: string) => transloco.translate(`resolution.account.tabs.${key}`);
  const list: WorkspaceTabItem[] = [];
  if (perms.mayRead) {
    list.push({ id: 'overview', label: t('overview'), purpose: t('overviewPurpose') });
    list.push({ id: 'timeline', label: t('timeline'), purpose: t('timelinePurpose') });
  }
  if (perms.mayRead || perms.mayReadDevicePermits) {
    list.push({ id: 'devices', label: t('devices'), purpose: t('devicesPurpose') });
  }
  if (perms.mayGrant) {
    list.push({ id: 'grants', label: t('grants'), purpose: t('grantsPurpose') });
    list.push({ id: 'coverage', label: t('coverage'), purpose: t('coveragePurpose') });
  }
  if (perms.mayRead || perms.mayRestrictions) {
    list.push({ id: 'restrictions', label: t('restrictions'), purpose: t('restrictionsPurpose') });
  }
  return list;
}

export function resolveAccountTab(
  rawTab: string | null,
  focus: LinkedFocus | null,
  mayRead: boolean,
): AccountTabId {
  if (!mayRead) {
    return 'devices';
  }
  if (focus === 'grant' || focus === 'trial') {
    return 'grants';
  }
  if (focus === 'capacity') {
    return 'overview';
  }
  return isAccountTabId(rawTab) ? rawTab : 'overview';
}
