import type { Request, Route } from '@playwright/test';
import type { ExportJobDto } from '../../../../shared/api/src/export-job';
import { type ShellScenario, type DeclaredShellError, type ShellApiResource } from './shell.fixture';

export const observedDeclaredErrors = new WeakMap<ShellScenario, Set<string>>();

export async function handleApiRoute(route: Route, scenario: ShellScenario): Promise<void> {
  const request = route.request();
  const declaredError = scenario.declaredErrors.find((error) => matchesError(request, error));
  if (declaredError) {
    const observed = observedDeclaredErrors.get(scenario) ?? new Set<string>();
    observed.add(`${declaredError.method}|${declaredError.url}|${declaredError.status}`);
    observedDeclaredErrors.set(scenario, observed);
    await fulfillJson(
      route,
      declaredError.body ?? { title: 'UiAudit.DeclaredError' },
      declaredError.status,
    );
    return;
  }

  const resource = resourceForRequest(request);
  if (!resource) {
    await route.abort('blockedbyclient');
    return;
  }
  if (scenario.apiStates[resource] === 'loading') {
    await new Promise<void>(() => undefined);
    return;
  }

  await fulfillKnownRequest(route, request, scenario);
}

function matchesError(request: Request, error: DeclaredShellError): boolean {
  return request.method() === error.method && request.url() === error.url;
}

function resourceForRequest(request: Request): ShellApiResource | null {
  const path = new URL(request.url()).pathname;
  if (request.method() === 'GET') {
    const resource = readResource(path);
    if (resource) return resource;
  }
  if (
    path === '/api/exports/jobs' ||
    /^\/api\/exports\/jobs\/[^/]+(?:\/file)?$/.test(path)
  ) {
    return 'exportJobs';
  }
  if (request.method() === 'POST' && path === '/api/sales/invoice-leases/reserve') {
    return 'offlineLease';
  }
  if (knownMutation(request)) return 'shops';
  return null;
}

function readResource(path: string): ShellApiResource | null {
  if (path === '/api/shops/me') return 'shops';
  if (/^\/api\/shops\/[^/]+$/.test(path)) return 'shopDetails';
  if (path === '/api/users') return 'users';
  if (path === '/api/sales') return 'sales';
  if (path === '/api/ping') return 'connectivity';
  if (path === '/api/items/stream') return 'itemStream';
  if (
    path === '/api/tills/capabilities' ||
    path === '/api/dashboard' ||
    path === '/api/auth/phone/availability' ||
    path === '/api/auth/sign-in-methods' ||
    /^\/api\/shops\/[^/]+\/setup\/preferences$/.test(path) ||
    /^\/api\/licensing\/shops\/[^/]+\/(?:trading-authority|status|notices)$/.test(path) ||
    ['/api/suppliers', '/api/suppliers/directory', '/api/bank-accounts', '/api/items'].includes(
      path,
    )
  ) {
    return 'shellData';
  }
  if (path === '/api/sales/offline-snapshot/stream') {
    return 'offlineSnapshot';
  }
  return null;
}

function knownMutation(request: Request): boolean {
  const path = new URL(request.url()).pathname;
  const method = request.method();
  return (
    (method === 'POST' &&
      [
        '/api/shops',
        '/api/shops/default',
        '/api/shops/switch',
        '/api/auth/login',
        '/api/auth/token/revoke',
      ].includes(path)) ||
    (method === 'PUT' && path === '/api/users/me') ||
    (method === 'POST' && path === '/api/users/me/change-password') ||
    (method === 'POST' && path === '/api/sales/invoice-leases/reserve') ||
    (method === 'PUT' && /^\/api\/shops\/[^/]+(?:\/bank-details)?$/.test(path))
  );
}

async function fulfillKnownRequest(
  route: Route,
  request: Request,
  scenario: ShellScenario,
): Promise<void> {
  const method = request.method();
  const path = new URL(request.url()).pathname;

  if (await fulfillAuthRequest(route, method, path, scenario)) return;
  if (await fulfillLicensingRequest(route, method, path, scenario)) return;
  if (await fulfillShopRequest(route, request, method, path, scenario)) return;
  if (await fulfillShellDataRequest(route, method, path, scenario)) return;

  await fulfillJson(route, scenario.session);
}

async function fulfillAuthRequest(
  route: Route,
  method: string,
  path: string,
  scenario: ShellScenario,
): Promise<boolean> {
  if (method === 'GET' && path === '/api/auth/phone/availability') {
    await fulfillJson(route, { enabled: false });
    return true;
  }
  if (method === 'GET' && path === '/api/auth/sign-in-methods') {
    await fulfillJson(route, { hasPassword: true });
    return true;
  }
  if (method === 'POST' && path === '/api/auth/login') {
    await fulfillJson(route, scenario.session);
    return true;
  }
  if (method === 'POST' && path === '/api/auth/token/revoke') {
    await route.fulfill({ status: 204 });
    return true;
  }
  return false;
}

async function fulfillLicensingRequest(
  route: Route,
  method: string,
  path: string,
  scenario: ShellScenario,
): Promise<boolean> {
  if (method !== 'GET' || !path.startsWith('/api/licensing/shops/')) {
    return false;
  }
  const shopId = path.split('/')[4] ?? scenario.session.activeShopId;
  if (/^\/api\/licensing\/shops\/[^/]+\/trading-authority$/.test(path)) {
    await fulfillJson(route, {
      schemaVersion: 1,
      shopId,
      enforced: false,
      authorityVerifiedAt: '2026-07-29T00:00:00.000Z',
      validUntil: '2099-01-01T00:00:00.000Z',
    });
    return true;
  }
  if (/^\/api\/licensing\/shops\/[^/]+\/status$/.test(path)) {
    await fulfillJson(route, activeShopLicenseStatus(shopId));
    return true;
  }
  if (/^\/api\/licensing\/shops\/[^/]+\/notices$/.test(path)) {
    await fulfillJson(route, {
      schemaVersion: 1,
      shopId,
      evaluatedAt: '2026-07-29T00:00:00.000Z',
      notices: [],
      nextDueAt: null,
      nextCursor: null,
    });
    return true;
  }
  return false;
}

async function fulfillShopRequest(
  route: Route,
  request: Request,
  method: string,
  path: string,
  scenario: ShellScenario,
): Promise<boolean> {
  if (method === 'GET' && path === '/api/shops/me') {
    await fulfillJson(route, scenario.shops);
    return true;
  }
  if (method === 'GET' && /^\/api\/shops\/[^/]+\/setup\/preferences$/.test(path)) {
    await fulfillJson(route, {
      version: 1,
      showOnStartup: false,
      sampleReceiptAcknowledgedAt: null,
      canSavePreferences: true,
    });
    return true;
  }
  if (method === 'GET' && path.startsWith('/api/shops/')) {
    const shopId = path.split('/').at(-1) ?? '';
    await fulfillJson(route, scenario.shopDetails[shopId]);
    return true;
  }
  if (method === 'PUT' && path.startsWith('/api/shops/')) {
    const segments = path.split('/');
    await fulfillJson(route, scenario.shopDetails[segments[3]]);
    return true;
  }
  if (method === 'POST' && (path === '/api/shops/switch' || path === '/api/shops/default')) {
    await fulfillShopSelection(route, request, path, scenario);
    return true;
  }
  return false;
}

async function fulfillShopSelection(
  route: Route,
  request: Request,
  path: string,
  scenario: ShellScenario,
): Promise<void> {
  const payload = request.postDataJSON() as { shopId?: string } | null;
  const nextShopId = payload?.shopId ?? scenario.session.activeShopId;
  const shops = scenario.shops.map((shop) => ({ ...shop, isDefault: shop.shopId === nextShopId }));
  if (path === '/api/shops/switch') {
    await fulfillJson(route, {
      accessToken: `${scenario.session.accessToken}-${nextShopId}`,
      accessTokenExpiresAt: scenario.session.accessTokenExpiresAt,
      activeShopId: nextShopId,
      scopeVersion: 2,
      shops,
    });
    return;
  }
  await fulfillJson(route, { ...scenario.session, activeShopId: nextShopId, shops });
}

async function fulfillShellDataRequest(
  route: Route,
  method: string,
  path: string,
  scenario: ShellScenario,
): Promise<boolean> {
  if (method === 'GET' && path === '/api/users') {
    await fulfillJson(route, scenario.users);
    return true;
  }
  if (method === 'GET' && path === '/api/sales') {
    await fulfillJson(route, {
      items: [],
      totalCount: 0,
      pageNumber: 1,
      pageSize: 20,
      summary: { periodSales: 0, invoiceCount: 0, refundAmount: 0 },
    });
    return true;
  }
  if (method === 'GET' && path === '/api/ping') {
    await fulfillJson(route, { serverTime: '2026-07-29T00:00:00.000Z' });
    return true;
  }
  if (method === 'GET' && path === '/api/tills/capabilities') {
    await fulfillJson(route, { enabled: false, mixedTenderEnabled: false, businessDate: '2026-07-29' });
    return true;
  }
  if (method === 'GET' && path === '/api/dashboard') {
    await fulfillJson(route, emptyDashboardOverview());
    return true;
  }
  if (method === 'GET' && path === '/api/items/stream') {
    await route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' });
    return true;
  }
  return fulfillExportOrCatalogRequest(route, method, path, scenario);
}

async function fulfillExportOrCatalogRequest(
  route: Route, method: string, path: string, scenario: ShellScenario,
): Promise<boolean> {
  if (method === 'GET' && path === '/api/exports/jobs') {
    await fulfillJson(route, { items: scenario.exportJobs, nextCursor: null });
    return true;
  }
  const exportJobMatch = path.match(/^\/api\/exports\/jobs\/([^/]+)$/);
  if (method === 'GET' && exportJobMatch) {
    const job = scenario.exportJobs.find((item) => item.id === exportJobMatch[1]);
    await fulfillJson(route, job ?? { code: 'ExportJob.NotFound' }, job ? 200 : 404);
    return true;
  }
  const exportFileMatch = path.match(/^\/api\/exports\/jobs\/([^/]+)\/file$/);
  if (method === 'GET' && exportFileMatch) {
    const job = scenario.exportJobs.find((item) => item.id === exportFileMatch[1]);
    await route.fulfill({
      status: 200,
      contentType: job?.contentType ?? 'application/octet-stream',
      headers: {
        'Content-Disposition': `attachment; filename="${job?.fileName ?? 'export-file.xlsx'}"`,
      },
      body: 'mock-export-file-bytes',
    });
    return true;
  }
  if (method === 'POST' && path === '/api/exports/jobs') {
    await queueExport(route, scenario);
    return true;
  }
  return fulfillCatalogAndOfflineRequest(route, method, path, scenario);
}

async function queueExport(route: Route, scenario: ShellScenario): Promise<void> {
  const body = route.request().postDataJSON() as {
    operationKey?: string;
    kind?: ExportJobDto['kind'];
    parameters?: Record<string, unknown>;
  } | null;
  await fulfillJson(
    route,
    {
      id: 'job-queued-mock',
      shopId: scenario.session.activeShopId,
      kind: body?.kind ?? 'Sales',
      state: 'Queued',
      operationKey: body?.operationKey ?? 'op-mock',
      parameters: body?.parameters ?? {},
      requestedBy: scenario.session.user.id,
      createdAt: '2026-07-29T09:45:00.000Z',
      startedAt: null,
      completedAt: null,
      expiresAt: null,
      fileName: null,
      contentType: null,
      sizeBytes: null,
      contentSha256: null,
      resultMetadata: null,
      errorCode: null,
      errorMessage: null,
      canDownload: false,
    } satisfies ExportJobDto,
    202,
  );
}

async function fulfillCatalogAndOfflineRequest(
  route: Route,
  method: string,
  path: string,
  scenario: ShellScenario,
): Promise<boolean> {
  if (method === 'GET' && path === '/api/suppliers/directory') {
    await fulfillJson(route, {
      items: [],
      totalCount: 0,
      pageNumber: 1,
      pageSize: 20,
      summary: { totalSuppliers: 0, activeSuppliers: 0, preferredSuppliers: 0, pendingPayables: 0 },
    });
    return true;
  }
  if (method === 'GET' && ['/api/suppliers', '/api/bank-accounts'].includes(path)) {
    await fulfillJson(route, []);
    return true;
  }
  if (method === 'GET' && path === '/api/items') {
    await fulfillJson(route, { items: [], totalCount: 0, pageNumber: 1, pageSize: 20 });
    return true;
  }
  if (method === 'GET' && path === '/api/sales/offline-snapshot/stream') {
    await route.fulfill({ status: 200, contentType: 'application/x-ndjson', body: '' });
    return true;
  }
  if (method === 'POST' && path === '/api/sales/invoice-leases/reserve') {
    await fulfillJson(route, reservedInvoiceLease(scenario.session.activeShopId));
    return true;
  }
  if (method === 'POST' && path === '/api/users/me/change-password') {
    await route.fulfill({ status: 204 });
    return true;
  }
  return false;
}

function reservedInvoiceLease(shopId: string) {
  return {
    leaseId: 'lease-ui-audit',
    shopId,
    deviceId: `device-${shopId}`,
    fiscalYear: '2026-2027',
    prefix: 'INV',
    numberPadding: 6,
    rangeStart: 1,
    rangeEnd: 100,
    nextNumber: 1,
    remainingCount: 100,
    reservedAt: '2026-07-29T00:00:00.000Z',
    expiresAt: '2099-01-01T00:00:00.000Z',
  };
}

function emptyDashboardEconomics() {
  return {
    version: 2,
    costBasis: 'recorded-sale-cost/1',
    netSalesExcludingTax: 0,
    cogs: 0,
    stockLoss: 0,
    returnedGoodsWastageIncludedInCogs: 0,
    grossTradingProfit: 0,
    operatingExpenses: 0,
    operatingProfit: 0,
    grossMarginPercent: null,
    markupPercent: null,
    unclassifiedExpenseCount: 0,
    unclassifiedExpenseAmount: 0,
    operatingProfitStatus: 'Complete',
    limitations: [],
  };
}

function emptyDashboardOverview() {
  return {
    generatedAt: '2026-07-29T09:30:00.000Z',
    startDate: '2026-07-01',
    endDate: '2026-07-29',
    salesCount: 0,
    salesRevenue: 0,
    hasNoSalesActivity: true,
    customerCreditDue: 0,
    netSalesBooked: 0,
    netProfit: 0,
    cancellationAmount: 0,
    cancellationCount: 0,
    economics: emptyDashboardEconomics(),
    netProfitChangePercent: null,
    netExpense: 0,
    supplierPayables: 0,
    lowStockItemCount: 0,
    alerts: [],
    salesTrendSeries: [],
    revenueVsExpenses: [],
    latestSales: [],
    stockValue: 0,
  };
}

function activeShopLicenseStatus(shopId: string) {
  return {
    schemaVersion: 1,
    shopId,
    evaluatedAt: '2026-07-29T00:00:00.000Z',
    state: 'Active',
    term: {
      termId: 'term-ui-audit',
      state: 'Active',
      evidenceState: 'Complete',
      basis: 'Paid',
      billingPeriod: 'Month',
      timeZone: 'Asia/Kolkata',
      startsAt: '2026-07-01T00:00:00.000Z',
      paidThrough: '2099-01-01T00:00:00.000Z',
      graceEndsAt: '2099-01-08T00:00:00.000Z',
      accessEndsAt: '2099-01-08T00:00:00.000Z',
      nextDeadline: '2099-01-01T00:00:00.000Z',
      nextPeriodEndsAt: null,
      coverageMode: 'Independent',
      purchasedCapacity: 1,
      memberAllowance: 5,
      sourceReference: 'ui-audit',
      developmentFixture: false,
      commercial: null,
    },
    accountId: null,
    observeOnly: true,
    entitlementSynchronization: 'NotAvailable',
    paymentVerification: 'NotAvailable',
  };
}

async function fulfillJson(route: Route, body: unknown, status = 200): Promise<void> {
  await route.fulfill({
    status,
    contentType: 'application/json',
    body: JSON.stringify(body),
  });
}
