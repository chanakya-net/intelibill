import { observeOnlyShopSetup } from '../support/shop-setup-mock';
import type { Page } from '@playwright/test';
import type { ExportJobDto } from '../../../../shared/api/src/export-job';
import type { AuthSession, UserShop } from '../../../src/app/core/auth/auth.models';
import type { SupportedLanguage } from '../../../src/app/core/i18n/language.constants';
import type { OfflineSalesDeviceSettings } from '../../../src/app/core/storage/offline-sales-device-settings.storage';
import type { ShopDetails } from '../../../src/app/features/shops/services/shop.service';
import type { ShopUser } from '../../../src/app/features/users/services/user-account.service';
import type { BrowserFailure } from '../support/audit-page';
import { mockExternalRequests } from '../support/audit-page';
import { handleApiRoute, observedDeclaredErrors } from './shell-routes';

const API_ORIGIN = 'http://localhost:5277';
const API_BASE = `${API_ORIGIN}/api`;
const AUTH_SESSION_KEY = 'inventory.auth.session.local';
const LANGUAGE_KEY = 'inventory.preferences.language';
const DEVICE_ID_PREFIX = 'intelibill.offlineSales.deviceId.v1';
const DEVICE_SETTINGS_PREFIX = 'intelibill.offlineSales.deviceSettings.v1';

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

export type ShellDirectoryUser = Omit<ShopUser, 'status' | 'membershipVersion'> & {
  readonly isLoginEnabled: boolean;
};

type ShellSession = AuthSession & {
  readonly activeShopId: string;
  readonly user: AuthSession['user'] & { readonly email: string };
};

export interface ShellScenario {
  readonly role: ShellRole;
  readonly locale: SupportedLanguage;
  readonly theme?: 'light' | 'dark';
  readonly palette?: string;
  readonly session: ShellSession;
  readonly shops: readonly UserShop[];
  readonly shopDetails: Readonly<Record<string, ShopDetails>>;
  readonly users: readonly ShellDirectoryUser[];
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
  const session: ShellSession = {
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
  const users: readonly ShellDirectoryUser[] = [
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
    window.print = () => undefined;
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

const isErrorList: (declaration: ShellScenario | readonly DeclaredShellError[]) =>
  declaration is readonly DeclaredShellError[] = Array.isArray;

export function filterDeclaredShellFailures(
  failures: readonly ShellBrowserFailure[],
  declaration: ShellScenario | readonly DeclaredShellError[],
): BrowserFailure[] {
  const declaredErrors = isErrorList(declaration) ? declaration : declaration.declaredErrors;
  const observedErrors = isErrorList(declaration)
    ? new Set<string>()
    : (observedDeclaredErrors.get(declaration) ?? new Set<string>());
  const loadingUrls = isErrorList(declaration)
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
