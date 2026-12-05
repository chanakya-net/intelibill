import type { TranslocoService } from '@jsverse/transloco';
import type { WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';

export function buildRestrictionsTabs(
  transloco: TranslocoService,
  accountId: string | null,
  options: { readonly includeSuspensions: boolean; readonly includeReopening: boolean },
): readonly WorkspaceTabItem[] {
  const queryParams = accountId ? { account: accountId } : undefined;
  const t = (key: string) => transloco.translate(`resolution.restrictionsTabs.${key}`);
  const tabs: WorkspaceTabItem[] = [];
  if (options.includeSuspensions) {
    tabs.push({
      id: 'suspensions',
      label: t('suspensions'),
      purpose: t('suspensionsPurpose'),
      route: '/restrictions',
      queryParams,
      exact: true,
    });
  }
  if (options.includeReopening) {
    tabs.push({
      id: 'reopening',
      label: t('reopening'),
      purpose: t('reopeningPurpose'),
      route: '/restrictions/reopening',
      queryParams,
      exact: true,
    });
  }
  return tabs;
}

export const SUSPENSION_PROPAGATION_LABELS = {
  Pending: 'Pending merchant acknowledgement',
  Acknowledged: 'Acknowledged by merchant service',
  NeedsReview: 'Delivery needs review',
  NoShops: 'Saved for future affiliated shops',
} as const;

export function suspensionErrorKey(code: string | null | undefined, hasPending: boolean): string {
  switch (code) {
    case 'Suspension.RecentMfaRequired': return 'resolution.restrictions.errors.recentMfa';
    case 'Suspension.VersionConflict': return 'resolution.restrictions.errors.versionConflict';
    case 'Suspension.NotFound': return 'resolution.restrictions.errors.notFound';
    case 'Suspension.InvalidRelease': return 'resolution.restrictions.errors.invalidRelease';
    case 'Suspension.Invalid': return 'resolution.restrictions.errors.invalid';
    default: return hasPending ? 'resolution.restrictions.errors.unconfirmed' : 'resolution.restrictions.errors.unavailable';
  }
}
