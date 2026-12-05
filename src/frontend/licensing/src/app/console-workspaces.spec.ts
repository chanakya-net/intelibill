import { DefaultUrlSerializer } from '@angular/router';
import { describe, expect, it } from 'vitest';

import { consoleNavGroups } from './console-navigation';
import { consoleWorkspaces, workspaceAccount } from './console-workspaces';

const account = '11111111-1111-4111-8111-111111111111';
const serializer = new DefaultUrlSerializer();

describe('account scope in workspace navigation', () => {
  it('uses the account in the path before the query and drops malformed identifiers', () => {
    expect(workspaceAccount(serializer.parse('/accounts/' + account + '/timeline?account=another'))).toBe(account);
    expect(workspaceAccount(serializer.parse('/accounts?account=' + account))).toBe(account);
    expect(workspaceAccount(serializer.parse('/accounts?account=another'))).toBeUndefined();
    expect(workspaceAccount(serializer.parse('/registered-shops'))).toBeUndefined();
  });

  it('shows scoped destinations for a selected account and keeps the registered shop directory global', () => {
    const grants = consoleNavGroups(['licensing-manager', 'shop-registrations.read']);
    const entries = consoleWorkspaces(grants, account).find(workspace => workspace.id === 'accounts')?.children;
    expect(entries).toEqual(expect.arrayContaining([
      expect.objectContaining({ route: '/accounts', queryParams: { account } }),
      expect.objectContaining({ route: '/accounts/' + account + '/timeline' }),
      expect.objectContaining({ route: '/accounts/' + account + '/coverage-transfers' }),
    ]));
    expect(entries?.find(item => item.route === '/registered-shops')?.queryParams).toBeUndefined();
    const unscoped = consoleWorkspaces(grants).find(workspace => workspace.id === 'accounts');
    expect(unscoped?.children.some(item => item.route.includes(account) || item.queryParams)).toBe(false);
  });

  it('keeps account reports and transfers out of a shop-directory-only session', () => {
    const grants = consoleNavGroups(['shop-registrations.read']);
    const workspace = consoleWorkspaces(grants, account).find(item => item.id === 'accounts');
    expect(workspace?.children.map(item => item.route)).toEqual(['/registered-shops']);
  });
});
