import type { Route, Routes } from '@angular/router';

import { SUPPORTED_LANGUAGES } from '../../src/app/core/i18n/language.constants';
import { AUDIT_VIEWPORTS } from './support/layout-assertions';
import type {
  AuditRole,
  AuditViewport,
  PrintProfile,
  RouteCoverageDiff,
  RouteManifestEntry,
  RouteState,
  RouteStateProfile,
} from './route-manifest.types';

const ALL_LOCALES = [...SUPPORTED_LANGUAGES];
const ALL_ROLES: readonly AuditRole[] = ['owner', 'manager', 'staff'];
const MANAGEMENT_ROLES: readonly AuditRole[] = ['owner', 'manager'];
const ALL_VIEWPORTS: readonly AuditViewport[] = AUDIT_VIEWPORTS.map((viewport) => viewport.name);
const ROUTE_STATE_PROFILES = {
  standard: ['default', 'loading', 'empty', 'error'],
  form: ['default', 'submitting', 'validation-error', 'error'],
  print: ['default', 'loading', 'error'],
  minimal: ['default'],
} as const satisfies Record<RouteStateProfile, readonly RouteState[]>;

export const ROUTE_MANIFEST: readonly RouteManifestEntry[] = [
  shellRoute('shops/setup'),
  shellRoute('shops/settings', MANAGEMENT_ROLES),
  shellRoute('shops/gst-preparation', ['owner']),
  printRoute('shops/setup/sample', 'shop-setup-sample'),
  shellRoute('tills'),
  shellRoute('payments/:receiptId', MANAGEMENT_ROLES, () => ({ receiptId: 'receipt-001' })),
  shellRoute('tills/expenses/:expenseId', MANAGEMENT_ROLES, () => ({ expenseId: 'expense-001' })),
  printRoute('tills/sessions/:id/print', 'till-close', () => ({ id: 'session-001' })),
  shellRoute('purchase-receipts/:receiptValueId', MANAGEMENT_ROLES, () => ({
    receiptValueId: 'receipt-001',
  })),
  shellRoute('supplier-returns/:returnId', MANAGEMENT_ROLES, () => ({ returnId: 'return-001' })),
  shellRoute('supplier-returns', MANAGEMENT_ROLES),
  printRoute('supplier-returns/:returnId/debit-note/print', 'supplier-debit-note', () => ({ returnId: 'return-001' })),
  shellRoute('supplier-bills', MANAGEMENT_ROLES),
  shellRoute('supplier-bills/new', MANAGEMENT_ROLES),
  shellRoute('supplier-bills/:billId', MANAGEMENT_ROLES, () => ({ billId: 'ab000000-0000-0000-0000-000000000001' })),
  publicRoute('auth/verify-email', 'form'),
  // Phone sign-in and enrollment. Reachable without a session, and it renders its own unavailable
  // state when the deployment has phone authentication switched off.
  publicRoute('auth/phone', 'form'),
  // Opened from an invitation email; the invited person may or may not be signed in yet.
  publicRoute('invitations/accept', 'form'),
  publicRoute('login', 'form'),
  publicRoute('forgot-password', 'form'),
  publicRoute('register', 'form'),
  publicRoute('reset-password', 'form'),
  printRoute('sales/:saleId/print', 'sale-invoice', () => ({ saleId: 'sale-001' })),
  printRoute('sales/returns/:saleReturnId/credit-note/print', 'credit-note', () => ({
    saleReturnId: 'return-001',
  })),
  printRoute('sales/credit-notes/:code/print', 'credit-note', () => ({ code: 'credit-note-001' })),
  printRoute('inventory/purchase-orders/:purchaseOrderId/print', 'purchase-order', () => ({
    purchaseOrderId: 'purchase-order-001',
  })),
  wildcardRoute(),
  shellRoute('account/security'),
  shellRoute('audit', ['owner']),
  shellRoute('billing'),
  shellRoute('billing/invitations'),
  shellRoute('billing/plans'),
  shellRoute('billing/trial', ['owner']),
  shellRoute('billing/status'),
  shellRoute('billing/accounts/:accountId/orders', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/share/shop/:targetId', ALL_ROLES, () => ({
    targetId: '00000000-0000-4000-8000-000000000002',
  })),
  shellRoute('billing/share/account/:targetId', ALL_ROLES, () => ({
    targetId: '00000000-0000-4000-8000-000000000003',
  })),
  shellRoute('billing/accounts/:accountId/checkout', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/accounts/:accountId/refunds', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/accounts/:accountId/status', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/accounts/:accountId/ownership-transfer', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/ownership-transfers'),
  shellRoute('billing/ownership-transfers/:transferId', ALL_ROLES, () => ({
    transferId: '00000000-0000-4000-8000-000000000003',
  })),
  shellRoute('billing/accounts/:accountId/members', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/accounts/:accountId/subscriptions/:termId/transfers', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    termId: '00000000-0000-4000-8000-000000000002',
  })),
  shellRoute('billing/accounts/:accountId/transfers', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/transfer-consent/:accountId/:shopId/:transferId', ['owner'], () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    shopId: 'ui-audit-shop',
    transferId: '00000000-0000-4000-8000-000000000004',
  })),
  shellRoute('billing/accounts/:accountId/subscriptions/:termId/early-replacements', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    termId: '00000000-0000-4000-8000-000000000002',
  })),
  shellRoute('billing/early-replacement-consent/:accountId/:shopId/:exceptionId', ['owner'], () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    shopId: 'ui-audit-shop',
    exceptionId: '00000000-0000-4000-8000-000000000003',
  })),
  shellRoute('billing/accounts/:accountId/subscriptions/:termId/replacements', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    termId: '00000000-0000-4000-8000-000000000002',
  })),
  shellRoute('billing/replacement-consent/:accountId/:shopId/:replacementId', ['owner'], () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    shopId: 'ui-audit-shop',
    replacementId: '00000000-0000-4000-8000-000000000003',
  })),
  shellRoute('billing/accounts/:accountId/subscriptions/:termId/slots', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    termId: '00000000-0000-4000-8000-000000000002',
  })),
  shellRoute('billing/slot-consent/:accountId/:shopId/:assignmentId', ['owner'], () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    shopId: 'ui-audit-shop',
    assignmentId: '00000000-0000-4000-8000-000000000003',
  })),
  shellRoute('billing/accounts/:accountId/coverage', ALL_ROLES, () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
  })),
  shellRoute('billing/consent/:accountId/:shopId/:requestId', ['owner'], () => ({
    accountId: '00000000-0000-4000-8000-000000000001',
    shopId: 'ui-audit-shop',
    requestId: '00000000-0000-4000-8000-000000000002',
  })),
  shellRoute('dashboard', MANAGEMENT_ROLES),
  shellRoute('sales/new'),
  shellRoute('sales/profit-loss', MANAGEMENT_ROLES),
  shellRoute('reports/tally', MANAGEMENT_ROLES),
  shellRoute('reports/gst', MANAGEMENT_ROLES),
  shellRoute('reports/gst/gstr1', MANAGEMENT_ROLES),
  shellRoute('reports/gst/gstr2b', MANAGEMENT_ROLES),
  shellRoute('reports/gst/gstr3b', MANAGEMENT_ROLES),
  shellRoute('sales/credit-notes'),
  shellRoute('sales/offline-reconciliation'),
  shellRoute('sales'),
  shellRoute('expenses'),
  shellRoute('bank-accounts'),
  shellRoute('inventory/purchase-orders/:purchaseOrderId', ALL_ROLES, () => ({
    purchaseOrderId: 'purchase-order-001',
  })),
  shellRoute('inventory/purchase-orders'),
  shellRoute('inventory/batch'),
  shellRoute('inventory/batches'),
  shellRoute('inventory/adjustments'),
  shellRoute('inventory'),
  shellRoute('services', MANAGEMENT_ROLES),
  shellRoute('suppliers'),
  shellRoute('customers'),
  shellRoute('users'),
  shellRoute('discounts', MANAGEMENT_ROLES),
];

export async function flattenRouteDestinations(routes: Routes, prefix = ''): Promise<string[]> {
  const destinations = await Promise.all(routes.map((route) => flattenRoute(route, prefix)));
  return destinations.flat();
}

export function diffRouteCoverage(
  routePaths: readonly string[],
  manifestPaths: readonly string[],
): RouteCoverageDiff {
  const routes = new Set(routePaths);
  const manifest = new Set(manifestPaths);

  return {
    missingFromManifest: [...routes].filter((path) => !manifest.has(path)).sort(),
    missingFromRoutes: [...manifest].filter((path) => !routes.has(path)).sort(),
  };
}

export function hasValidRouteStateProfile(
  entry: Pick<RouteManifestEntry, 'stateProfile' | 'states'>,
): boolean {
  const expectedStates = ROUTE_STATE_PROFILES[entry.stateProfile];

  return (
    expectedStates !== undefined &&
    expectedStates.length === entry.states.length &&
    expectedStates.every((state, index) => entry.states[index] === state)
  );
}

function publicRoute(path: string, stateProfile: RouteStateProfile): RouteManifestEntry {
  return metadata(path, 'public', 'anonymous', stateProfile, []);
}

function printRoute(
  path: string,
  document: PrintProfile['document'],
  parameterFactory?: NonNullable<RouteManifestEntry['parameterFactory']>,
): RouteManifestEntry {
  return {
    ...metadata(path, 'standalone-print', 'authenticated', 'print', ALL_ROLES),
    parameterFactory,
    printProfile: { document, layout: 'print' },
    intentionalLayoutExceptions: [{ reason: 'standalone-print' }],
  };
}

function wildcardRoute(): RouteManifestEntry {
  return metadata('**', 'wildcard', 'anonymous', 'minimal', []);
}

function shellRoute(
  path: string,
  roles: readonly AuditRole[] = ALL_ROLES,
  parameterFactory?: NonNullable<RouteManifestEntry['parameterFactory']>,
): RouteManifestEntry {
  return { ...metadata(path, 'shell', 'authenticated', 'standard', roles), parameterFactory };
}

function metadata(
  path: string,
  zone: RouteManifestEntry['zone'],
  authMode: RouteManifestEntry['authMode'],
  stateProfile: RouteStateProfile,
  roles: readonly AuditRole[],
): RouteManifestEntry {
  return {
    path,
    zone,
    authMode,
    stateProfile,
    states: ROUTE_STATE_PROFILES[stateProfile],
    roles,
    featureFlags: [],
    locales: ALL_LOCALES,
    viewports: ALL_VIEWPORTS,
    intentionalLayoutExceptions: [],
  };
}

async function flattenRoute(route: Route, prefix: string): Promise<string[]> {
  if (route.redirectTo !== undefined) {
    return [];
  }

  const path = joinPath(prefix, route.path);
  const children = route.children ?? (await loadChildren(route));

  if (children !== undefined) {
    return flattenRouteDestinations(children, path);
  }

  return route.path === undefined ? [] : [path];
}

async function loadChildren(route: Route): Promise<Routes | undefined> {
  if (route.loadChildren === undefined) {
    return undefined;
  }

  const loaded = await route.loadChildren();
  return Array.isArray(loaded) ? loaded : undefined;
}

function joinPath(prefix: string, path: string | undefined): string {
  return [prefix, path].filter((segment): segment is string => Boolean(segment)).join('/');
}
