import type { DestroyRef } from '@angular/core';
import type { IbShortcutRegistryService, IbTagTone } from '@intelibill/ui';
import type { WorkspaceTabItem } from '../../core/ui/workspace-tabs.component';
import type { AdminSessionService } from '../auth/admin-session.service';
import { allowedAccessKinds } from './access-attention-api.service';

export type AttentionOutcome = 'idle' | 'loading' | 'denied' | 'session' | 'invalid' | 'unavailable' | 'restart';

export const attentionUuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

export function mapAttentionOutcome(status: number): AttentionOutcome {
  const map: Readonly<Record<number, AttentionOutcome>> = { 401: 'session', 403: 'denied', 400: 'invalid', 409: 'restart' };
  return map[status] ?? 'unavailable';
}

export function financeStatusTone(status: string): IbTagTone {
  const lower = status.toLowerCase();
  if (lower.includes('fail') || lower.includes('overdue') || lower.includes('missing') || lower.includes('unmatched')) return 'danger';
  if (lower.includes('unknown') || lower.includes('pending') || lower.includes('open') || lower.includes('hold')) return 'warn';
  return 'info';
}

export function accessStatusTone(status: string): IbTagTone {
  const lower = status.toLowerCase();
  if (lower.includes('dead') || lower.includes('fail') || lower.includes('stale') || lower.includes('expired')) return 'danger';
  if (lower.includes('ending') || lower.includes('pending') || lower.includes('open') || lower.includes('review')) return 'warn';
  return 'info';
}

export function normalizeAttentionAccount(raw: string | null | undefined): string {
  const value = (raw ?? '').trim().toLowerCase();
  return attentionUuid.test(value) ? value : '';
}

export function attentionAuthorityKey(session: AdminSessionService, mayRead: boolean): string {
  return [session.adminId(), session.sessionId(), session.state(), session.capabilities().join(','), mayRead].join('|');
}

export function registerAttentionShortcuts(
  shortcuts: IbShortcutRegistryService,
  destroyRef: DestroyRef,
  prefix: string,
  labels: { readonly group: string; readonly account: string; readonly refresh: string },
  handlers: { readonly focusAccount: () => void; readonly refresh: () => void },
): void {
  shortcuts.registerMany(
    [
      {
        id: `${prefix}-focus-filter`,
        keys: '/',
        displayKeys: ['/'],
        label: labels.account,
        group: labels.group,
        run: handlers.focusAccount,
      },
      {
        id: `${prefix}-refresh`,
        keys: 'r',
        displayKeys: ['R'],
        label: labels.refresh,
        group: labels.group,
        run: handlers.refresh,
      },
    ],
    destroyRef,
  );
}

export function buildAttentionTabs(
  capabilities: readonly string[],
  translate: (key: string) => string,
): readonly WorkspaceTabItem[] {
  const tabs: WorkspaceTabItem[] = [];
  if (capabilities.includes('billing')) {
    tabs.push({ id: 'finance', label: translate('attentionHub.financeTab'), purpose: translate('attentionHub.financePurpose') });
  }
  if (allowedAccessKinds(capabilities).length > 0) {
    tabs.push({ id: 'access', label: translate('attentionHub.accessTab'), purpose: translate('attentionHub.accessPurpose') });
  }
  return tabs;
}

export function attentionTabRoute(tabId: string): string {
  return tabId === 'finance' ? '/attention/finance' : '/attention/access';
}
