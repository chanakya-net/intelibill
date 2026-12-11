import { observeOnlyShopSetup } from '../support/shop-setup-mock';
import type { Page, Request, Route } from '@playwright/test';

import type { ExportJobDto } from '../../../../shared/api/src/export-job';
import type { AuthSession, UserShop } from '../../../src/app/core/auth/auth.models';
import type { SupportedLanguage } from '../../../src/app/core/i18n/language.constants';
import type { OfflineSalesDeviceSettings } from '../../../src/app/core/storage/offline-sales-device-settings.storage';
import type { ShopDetails } from '../../../src/app/features/shops/services/shop.service';
import type { ShopUser } from '../../../src/app/features/users/services/user-account.service';
import type { BrowserFailure } from '../support/audit-page';
import { mockExternalRequests } from '../support/audit-page';

const API_ORIGIN = 'http://localhost:5277';
const API_BASE = `${API_ORIGIN}/api`;
const AUTH_SESSION_KEY = 'inventory.auth.session.local';
const LANGUAGE_KEY = 'inventory.preferences.language';
const DEVICE_ID_PREFIX = 'intelibill.offlineSales.deviceId.v1';
const DEVICE_SETTINGS_PREFIX = 'intelibill.offlineSales.deviceSettings.v1';
const observedDeclaredErrors = new WeakMap<ShellScenario, Set<string>>();

export type ShellRole = 'Owner' | 'Manager' | 'Staff';
export type ShellApiResource =
  | 'shops'
  | 'shopDetails'
  | 'users'
  | 'sales'
  | 'connectivity'
  | 'itemStream'
  | 'shellData'
  | 'exportJobs'
  | 'offlineSnapshot'
  | 'offlineLease';
export type ShellApiState = 'ready' | 'loading';

export interface DeclaredShellError {
  readonly method: string;
  readonly url: string;
  readonly status: number;
  readonly body?: unknown;
}

export interface ShellScenario {
  readonly role: ShellRole;
  readonly locale: SupportedLanguage;
  readonly theme?: 'light' | 'dark';
  readonly palette?: string;
  readonly session: AuthSession;
  readonly shops: readonly UserShop[];
  readonly shopDetails: Readonly<Record<string, ShopDetails>>;
  readonly users: readonly ShopUser[];
  readonly offlineSettings: Readonly<Record<string, OfflineSalesDeviceSettings>>;
  readonly exportJobs: readonly ExportJobDto[];
  readonly apiStates: Readonly<Partial<Record<ShellApiResource, ShellApiState>>>;
  readonly declaredErrors: readonly DeclaredShellError[];
}

export interface ShellScenarioOptions {
  readonly role?: ShellRole;
  readonly locale?: SupportedLanguage;
  readonly theme?: 'light' | 'dark';
  readonly palette?: string;
  readonly offlineEnabled?: boolean;
  readonly longLabels?: boolean;
  readonly exportJobs?: readonly ExportJobDto[];
  readonly apiStates?: ShellScenario['apiStates'];
  readonly declaredErrors?: readonly DeclaredShellError[];
}

export interface ShellBrowserFailure extends BrowserFailure {
  readonly method?: string;
}

export const SHELL_ENGLISH_VIEWPORTS = [
  { name: 'mobile', width: 360, height: 800 },
  { name: 'tablet', width: 768, height: 1024 },
  { name: 'landscape', width: 1024, height: 768 },
  { name: 'desktop', width: 1440, height: 900 },
] as const;

export const SHELL_LOCALE_VIEWPORTS = [
  SHELL_ENGLISH_VIEWPORTS[0],
  SHELL_ENGLISH_VIEWPORTS[3],
] as const;

export function createShellScenario(options: ShellScenarioOptions = {}): ShellScenario {
  const role = options.role ?? 'Owner';
  const locale = options.locale ?? 'en-IN';
  const shops = createShops(role, options.longLabels ?? false);
  const user = {
    id: `user-${role.toLowerCase()}`,
    email: `${role.toLowerCase()}@ui-audit.example`,
    phoneNumber: '+919999999999',
    firstName: options.longLabels ? 'Alexandria-Cassandra-Long-Profile-Name' : role,
    lastName: 'Auditor',
    language: locale,
  };
  const session: AuthSession = {
    accessToken: `ui-audit-${role.toLowerCase()}-access`,
    refreshToken: `ui-audit-${role.toLowerCase()}-refresh`,
    accessTokenExpiresAt: new Date(Date.now() + 2 * 3_600_000).toISOString(),
    refreshTokenExpiresAt: new Date(Date.now() + 24 * 3_600_000).toISOString(),
    rememberMe: true,
    user,
    activeShopId: shops[0].shopId,
    shops,
  };
  const shopDetails = Object.fromEntries(
    shops.map((shop, index) => [shop.shopId, createShopDetails(shop, index, user.id)]),
  );
  const users: readonly ShopUser[] = [
    {
      userId: user.id,
      firstName: user.firstName,
      lastName: user.lastName,
      email: user.email,
      phoneNumber: user.phoneNumber,
      role,
      isLoginEnabled: true,
      shopIds: shops.map((shop) => shop.shopId),
    },
  ];
  const offlineSettings = Object.fromEntries(
    shops.map((shop) => [
      shop.shopId,
      createOfflineSettings(shop.shopId, user.id, options.offlineEnabled ?? false),
    ]),
  );

  return {
    role,
    locale,
    theme: options.theme,
    palette: options.palette,
    session,
    shops,
    shopDetails,
    users,
    offlineSettings,
    exportJobs: options.exportJobs ?? [],
    apiStates: options.apiStates ?? {},
    declaredErrors: options.declaredErrors ?? [],
  };
}

export async function installShellFixture(page: Page, scenario: ShellScenario): Promise<void> {
  await page.evaluate(() => {
    (window as any).print = () => undefined;
  });
  await mockExternalRequests(page);
  await seedShellStorage(page, scenario);
  await installShellRoutes(page, scenario);
}

export async function installShellRoutes(page: Page, scenario: ShellScenario): Promise<void> {
  await page.route(`${API_BASE}/**`, async (route) => {
    await handleApiRoute(route, scenario);
  });
}

export function filterDeclaredShellFailures(
  failures: readonly ShellBrowserFailure[],
  declaration: ShellScenario | readonly DeclaredShellError[],
): BrowserFailure[] {
  const declaredErrors = Array.isArray(declaration) ? declaration : declaration.declaredErrors;
  const observedErrors = Array.isArray(declaration)
    ? new Set<string>()
    : (observedDeclaredErrors.get(declaration) ?? new Set<string>());
  const loadingUrls = Array.isArray(declaration)
    ? new Set<string>()
    : loadingRequestUrls(declaration);

  return failures.filter((failure) => {
    if (
      failure.kind === 'request' &&
      failure.message === 'net::ERR_ABORTED' &&
      failure.url &&
      loadingUrls.has(failure.url)
    ) {
      return false;
    }
    if (
      failure.kind === 'console' &&
      [...observedErrors].some((key) =>
        failure.message.includes(`status of ${key.split('|').at(-1)} `),
      )
    ) {
      return false;
    }
    if (failure.kind !== 'response' || !failure.url) {
      return true;
    }

    const status = Number.parseInt(failure.message.replace('HTTP ', ''), 10);
    return !declaredErrors.some(
      (declared) =>
        declared.url === failure.url &&
        declared.status === status &&
        (!failure.method || declared.method === failure.method),
    );
  });
}

function loadingRequestUrls(scenario: ShellScenario): ReadonlySet<string> {
  const urls = new Set<string>();
  if (scenario.apiStates.shopDetails === 'loading') {
    for (const shop of scenario.shops) {
      urls.add(`${API_BASE}/shops/${shop.shopId}`);
    }
  }
  if (scenario.apiStates.offlineSnapshot === 'loading') {
    urls.add(`${API_BASE}/sales/offline-snapshot/stream?ngsw-bypass=true`);
  }
  return urls;
}

function createShops(role: ShellRole, longLabels: boolean): readonly UserShop[] {
  const prefix = longLabels
    ? 'Very Long International Wholesale and Retail Shop Name'
    : 'Audit Shop';

  return [
    {
      shopId: 'shop-primary',
      shopName: `${prefix} Primary`,
      role,
      isDefault: true,
      lastUsedAt: '2026-07-29T00:00:00.000Z',
    },
    {
      shopId: 'shop-secondary',
      shopName: `${prefix} Secondary`,
      role,
      isDefault: false,
      lastUsedAt: '2026-07-28T00:00:00.000Z',
    },
  ];
}

function createShopDetails(shop: UserShop, index: number, userId: string): ShopDetails {
  return {
    shopId: shop.shopId,
    setupAccess: observeOnlyShopSetup(shop.shopId, shop.role === 'Owner'),
    name: shop.shopName,
    address: '123 Deterministic Audit Avenue',
    city: 'Bengaluru',
    state: 'Karnataka',
    pincode: index === 0 ? '560001' : '560002',
    contactPerson: 'UI Audit',
    mobileNumber: '+919999999999',
    gstNumber: '29ABCDE1234F1Z5',
    canUseGstReturns: true,
    bankName: 'Audit Bank',
    bankAccountNumber: '1234567890',
    bankAccountType: 'Current',
    ifscCode: 'AUDT0000001',
    accountHolderName: shop.shopName,
    logoUrl: null,
    members: [
      {
        userId,
        firstName: 'UI',
        lastName: 'Audit',
        email: 'audit@example.test',
        phoneNumber: '+919999999999',
        role: shop.role,
      },
    ],
  };
}

function createOfflineSettings(
  shopId: string,
  userId: string,
  enabled: boolean,
): OfflineSalesDeviceSettings {
  return {
    shopId,
    deviceId: `device-${shopId}`,
    label: `Audit device for ${shopId}`,
    enabled,
    enabledAt: enabled ? '2026-07-29T00:00:00.000Z' : null,
    enabledByUserId: enabled ? userId : null,
    enabledByUserName: enabled ? 'UI Audit' : null,
    lastCompleteSnapshotAt: enabled ? '2026-07-29T00:00:00.000Z' : null,
    lastApiVerifiedAt: enabled ? '2026-07-29T00:00:00.000Z' : null,
    lastSnapshotWarningMarker: null,
    lastReservedLease: enabled
      ? {
          leaseId: 'lease-ui-audit',
          fiscalYear: '2026-2027',
          remainingCount: 100,
          expiresAt: '2099-01-01T00:00:00.000Z',
        }
      : null,
  };
}

async function seedShellStorage(page: Page, scenario: ShellScenario): Promise<void> {
  await page.addInitScript(
    ({ session, locale, theme, palette, settings, authKey, languageKey, devicePrefix, settingsPrefix }) => {
      localStorage.clear();
      sessionStorage.clear();
      localStorage.setItem(authKey, JSON.stringify(session));
      localStorage.setItem(languageKey, locale);
      if (theme) {
        localStorage.setItem('intelibill.theme.v1', theme);
      }
      if (palette) {
        localStorage.setItem('intelibill.merchant.palette.v1', palette);
      }
      for (const value of Object.values(settings)) {
        localStorage.setItem(`${devicePrefix}:${value.shopId}`, value.deviceId);
        localStorage.setItem(
          `${settingsPrefix}:${value.shopId}:${value.deviceId}`,
          JSON.stringify(value),
        );
      }
    },
    {
      session: scenario.session,
      locale: scenario.locale,
      theme: scenario.theme ?? null,
      palette: scenario.palette ?? null,
      settings: scenario.offlineSettings,
      authKey: AUTH_SESSION_KEY,
      languageKey: LANGUAGE_KEY,
      devicePrefix: DEVICE_ID_PREFIX,
      settingsPrefix: DEVICE_SETTINGS_PREFIX,
    },
  );
}

async function handleApiRoute(route: Route, scenario: ShellScenario): Promise<void> {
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
  if (request.method() === 'GET' && path === '/api/shops/me') return 'shops';
  if (request.method() === 'GET' && /^\/api\/shops\/[^/]+$/.test(path)) return 'shopDetails';
  if (request.method() === 'GET' && path === '/api/users') return 'users';
  if (request.method() === 'GET' && path === '/api/sales') return 'sales';
  if (request.method() === 'GET' && path === '/api/ping') return 'connectivity';
  if (request.method() === 'GET' && path === '/api/items/stream') return 'itemStream';
  if (
    path === '/api/exports/jobs' ||
    /^\/api\/exports\/jobs\/[^/]+(?:\/file)?$/.test(path)
  ) {
    return 'exportJobs';
  }
  if (
    request.method() === 'GET' &&
    (path === '/api/tills/capabilities' ||
      path === '/api/dashboard' ||
      path === '/api/auth/phone/availability' ||
      path === '/api/auth/sign-in-methods' ||
      /^\/api\/shops\/[^/]+\/setup\/preferences$/.test(path) ||
      /^\/api\/licensing\/shops\/[^/]+\/(?:trading-authority|status|notices)$/.test(path) ||
      ['/api/suppliers', '/api/suppliers/directory', '/api/bank-accounts', '/api/items'].includes(
        path,
      ))
  ) {
    return 'shellData';
  }
  if (request.method() === 'GET' && path === '/api/sales/offline-snapshot/stream') {
    return 'offlineSnapshot';
  }
  if (request.method() === 'POST' && path === '/api/sales/invoice-leases/reserve') {
    return 'offlineLease';
  }
  if (knownMutation(request)) return 'shops';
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
  if (method === 'GET' && path === '/api/exports/jobs') {
    await fulfillJson(route, { items: scenario.exportJobs, nextCursor: null });
    return true;
  }
  const exportJobMatch = path.match(/^\/api\/exports\/jobs\/([^/]+)$/);
  if (method === 'GET' && exportJobMatch?.[1]) {
    const job = scenario.exportJobs.find((item) => item.id === exportJobMatch[1]);
    await fulfillJson(route, job ?? { code: 'ExportJob.NotFound' }, job ? 200 : 404);
    return true;
  }
  const exportFileMatch = path.match(/^\/api\/exports\/jobs\/([^/]+)\/file$/);
  if (method === 'GET' && exportFileMatch?.[1]) {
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
    return true;
  }
  return fulfillCatalogAndOfflineRequest(route, method, path, scenario);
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
