import type { TranslocoService } from '@jsverse/transloco';
import type { WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';

export const COVERAGE_UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const COVERAGE_RELEASING_CODES = new Set([
  'Coverage.ExceptionChanged',
  'Coverage.ExceptionConsentsRequired',
  'Coverage.ExceptionInvalid',
]);

export function buildCoverageTabs(
  transloco: TranslocoService,
  accountId: string,
  includeTransfersWithoutAccount = false,
): readonly WorkspaceTabItem[] {
  const t = (key: string) => transloco.translate(`resolution.coverageTabs.${key}`);
  const tabs: WorkspaceTabItem[] = [{
    id: 'exceptions',
    label: t('exceptions'),
    purpose: t('exceptionsPurpose'),
    route: accountId ? ['/accounts', accountId, 'coverage-exceptions'] : '/coverage-exceptions',
  }];
  if (accountId || includeTransfersWithoutAccount) {
    tabs.push({
      id: 'transfers',
      label: t('transfers'),
      purpose: t('transfersPurpose'),
      route: accountId ? ['/accounts', accountId, 'coverage-transfers'] : '/accounts',
    });
  }
  return tabs;
}
