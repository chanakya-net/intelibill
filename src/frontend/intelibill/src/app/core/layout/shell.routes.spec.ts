import { describe, expect, it } from 'vitest';

import { auditRoutes } from '../../features/audit/audit.routes';
import { billingRoutes } from '../../features/billing/billing.routes';
import { gstReturnsGuard, gstReturnsRoutes } from '../../features/gst-returns/gst-returns.routes';
import { auditGuard } from '../guards/audit.guard';
import { profitLossGuard } from '../guards/profit-loss.guard';
import { shellRoutes } from './shell.routes';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('shell routes', () => {
  it('registers purchase order list and detail routes', () => {
    const shellRoute = shellRoutes.find((route) => route.path === '');
    const childRoutes = shellRoute?.children ?? [];

    const listRoute = childRoutes.find((route) => route.path === 'inventory/purchase-orders');
    const detailRoute = childRoutes.find(
      (route) => route.path === 'inventory/purchase-orders/:purchaseOrderId',
    );

    expect(listRoute).toBeDefined();
    expect(detailRoute).toBeDefined();
    expect(listRoute?.loadComponent).toBeDefined();
    expect(detailRoute?.loadComponent).toBeDefined();
  });

  it('registers the sales credit notes route', () => {
    const shellRoute = shellRoutes.find((route) => route.path === '');
    const childRoutes = shellRoute?.children ?? [];

    const creditNotesRoute = childRoutes.find((route) => route.path === 'sales/credit-notes');

    expect(creditNotesRoute).toBeDefined();
    expect(creditNotesRoute?.loadComponent).toBeDefined();
  });

  it('registers the offline reconciliation console before the sales history route', () => {
    const shellRoute = shellRoutes.find((route) => route.path === '');
    const childRoutes = shellRoute?.children ?? [];

    const consoleIndex = childRoutes.findIndex((route) => route.path === 'sales/offline-reconciliation');
    const salesIndex = childRoutes.findIndex((route) => route.path === 'sales');

    expect(consoleIndex).toBeGreaterThanOrEqual(0);
    expect(childRoutes[consoleIndex]?.loadComponent).toBeDefined();
    expect(consoleIndex).toBeLessThan(salesIndex);
  });

  it('registers purchase order detail route before list route', () => {
    const shellRoute = shellRoutes.find((route) => route.path === '');
    const childRoutes = shellRoute?.children ?? [];

    const detailIndex = childRoutes.findIndex(
      (route) => route.path === 'inventory/purchase-orders/:purchaseOrderId',
    );
    const listIndex = childRoutes.findIndex((route) => route.path === 'inventory/purchase-orders');

    expect(detailIndex).toBeGreaterThanOrEqual(0);
    expect(listIndex).toBeGreaterThanOrEqual(0);
    expect(detailIndex).toBeLessThan(listIndex);
  });

  it('keeps billing and its status and checkout pages lazily loaded', () => {
    const childRoutes = shellRoutes.find((route) => route.path === '')?.children ?? [];
    const billing = childRoutes.find((route) => route.path === 'billing');

    expect(billing?.loadChildren).toBeDefined();
    expect(billing?.component).toBeUndefined();
    for (const path of ['status', 'accounts/:accountId/status', 'accounts/:accountId/checkout']) {
      const route = billingRoutes.find((candidate) => candidate.path === path);
      expect(route?.loadComponent).toBeDefined();
      expect(route?.component).toBeUndefined();
    }
  });

  it('guards the lazy Tally reports route for owners and managers', () => {
    const children = shellRoutes.find(route => route.path === '')?.children ?? [];
    const tally = children.find(route => route.path === 'reports/tally');

    expect(tally?.loadComponent).toBeDefined();
    expect(tally?.canActivate).toContain(profitLossGuard);
  });

  it('registers GST returns area lazily under reports/gst with guarded GSTR-2B reconciliation', () => {
    const childRoutes = shellRoutes.find((route) => route.path === '')?.children ?? [];
    const gstRoute = childRoutes.find((route) => route.path === 'reports/gst');

    expect(gstRoute?.loadChildren).toBeDefined();
    expect(gstRoute?.component).toBeUndefined();

    const overview = gstReturnsRoutes.find((candidate) => candidate.path === '');
    const gstr1 = gstReturnsRoutes.find((candidate) => candidate.path === 'gstr1');
    expect(overview?.loadComponent).toBeDefined();
    expect(gstr1?.loadComponent).toBeDefined();

    const gstr2b = gstReturnsRoutes.find((candidate) => candidate.path === 'gstr2b');
    expect(gstr2b?.loadComponent).toBeDefined();
    expect(gstr2b?.canActivate).toContain(gstReturnsGuard);
  });

  it('guards the lazy audit log route for owners only', () => {
    const childRoutes = shellRoutes.find((route) => route.path === '')?.children ?? [];
    const auditRoute = childRoutes.find((route) => route.path === 'audit');

    expect(auditRoute?.loadChildren).toBeDefined();
    expect(auditRoute?.component).toBeUndefined();
    expect(auditRoute?.canActivate).toContain(auditGuard);

    const auditIndex = auditRoutes.find((candidate) => candidate.path === '');
    expect(auditIndex?.loadComponent).toBeDefined();
    expect(auditIndex?.providers?.length).toBeGreaterThan(0);
  });
});
