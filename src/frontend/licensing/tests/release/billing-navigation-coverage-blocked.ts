import { serveChoices, selectFixture } from './record-picker-fixture';
import { type Page, expect } from '@playwright/test';

type Dictionary = Record<string, Record<string, unknown>>;

const ACCOUNT_ID = '33333333-3333-4333-8333-333333333333';
const DEST_ACCOUNT_ID = '44444444-4444-4444-8444-444444444444';
const EXCEPTION_ID = '55555555-5555-4555-8555-555555555555';
const TRANSFER_ID = '66666666-6666-4666-8666-666666666666';
const TERM_ID = '77777777-7777-4777-8777-777777777777';
const NORTH_ID = '11111111-1111-4111-8111-111111111111';
const SOUTH_ID = '22222222-2222-4222-8222-222222222222';
const OWNER_ID = '88888888-8888-4888-8888-888888888888';
const HEX64 = 'a'.repeat(64);

const PAID_CUTOVER = '2028-02-14T14:00:00.123456Z';
const NORMAL_RENEWAL = '2028-02-29T18:30:59.123456Z';
const PERMIT_DEADLINE = '2028-02-17T10:00:00.654321Z';

const BLOCKED_EXCEPTION_LIST = {
  accountId: ACCOUNT_ID,
  evaluatedAt: '2028-02-15T10:00:00Z',
  items: [{
    exceptionId: EXCEPTION_ID,
    accountId: ACCOUNT_ID,
    termId: TERM_ID,
    proposalRevision: 1,
    outgoingShopId: NORTH_ID,
    outgoingShopName: 'North',
    incomingShopId: SOUTH_ID,
    incomingShopName: 'South',
    normalRenewalAt: NORMAL_RENEWAL,
    requestedEarlyStartAt: '2028-02-14T10:00:00Z',
    paidCutoverAt: PAID_CUTOVER,
    overlapDisposition: 'CourtesyBridge',
    observedPermitDeadline: PAID_CUTOVER,
    state: 'Blocked',
    outgoingConsentState: 'Accepted',
    incomingConsentState: 'Accepted',
    outgoingActivation: 'Pending',
    incomingActivation: 'Pending',
    courtesyActivation: 'Pending',
    courtesyGrantId: null,
    createdAt: '2028-02-14T09:00:00Z',
  }],
};

const BLOCKED_EXCEPTION_PREVIEW = {
  exceptionId: EXCEPTION_ID,
  accountId: ACCOUNT_ID,
  termId: TERM_ID,
  proposalRevision: 1,
  sourceHash: HEX64,
  termsDigest: HEX64,
  grantScopeVersion: 0,
  outgoingShopId: NORTH_ID,
  outgoingShopName: 'North',
  outgoingAffiliationId: NORTH_ID,
  incomingShopId: SOUTH_ID,
  incomingShopName: 'South',
  incomingAffiliationId: SOUTH_ID,
  capacity: 3,
  memberAllowance: 5,
  normalRenewalAt: NORMAL_RENEWAL,
  requestedEarlyStartAt: '2028-02-14T10:00:00Z',
  paidCutoverAt: PAID_CUTOVER,
  overlapDisposition: 'CourtesyBridge',
  observedPermitDeadline: PAID_CUTOVER,
  observedAt: '2028-02-15T10:00:00Z',
  lastContactAt: '2028-02-14T10:00:00Z',
  lastSynchronizedAt: null,
  observedPermitCount: 1,
  disconnectedQueuesUnknown: true,
  disconnectedQueuesNotice: 'Disconnected device queues are unknown.',
  billingOwnerUserId: OWNER_ID,
  billingOwnerRevision: 1,
  billingOwnerCurrent: true,
  billingOwnerAcknowledged: true,
  outgoingConsent: {
    leg: 'Outgoing', shopId: NORTH_ID, shopName: 'North', status: 'Accepted',
    eventId: NORTH_ID, actorId: OWNER_ID, authorityVersion: 1, activeMembers: 1, recordedAt: '2028-02-14T10:00:00Z',
  },
  incomingConsent: {
    leg: 'Incoming', shopId: SOUTH_ID, shopName: 'South', status: 'Accepted',
    eventId: SOUTH_ID, actorId: OWNER_ID, authorityVersion: 1, activeMembers: 1, recordedAt: '2028-02-14T10:00:00Z',
  },
  requestReason: 'Branch relocating early',
  state: 'Blocked',
  stateReason: null,
  canApprove: false,
  blockingReasons: ['PaidCutoverElapsed', 'ProposalStale'],
  courtesyGrantWillBeCreated: false,
  courtesyStartsAt: null,
  courtesyEndsAt: null,
  approval: null,
};

const BLOCKED_TRANSFER_LIST = [{
  transferId: TRANSFER_ID,
  shopName: 'North',
  destinationAccountId: DEST_ACCOUNT_ID,
}];

const BLOCKED_TRANSFER_REVIEW = {
  transferId: TRANSFER_ID,
  shopId: NORTH_ID,
  sourceAccountId: ACCOUNT_ID,
  destinationAccountId: DEST_ACCOUNT_ID,
  shopName: 'North',
  sourceAccountName: 'Original Billing',
  destinationAccountName: 'Successor Billing',
  sourceTerms: [{ termId: TERM_ID, startsAt: '2028-01-31T18:30:00Z', paidThroughAt: NORMAL_RENEWAL }],
  destinationTerms: [],
  cutoverAt: '2028-02-16T10:00:00Z',
  sourcePaidThroughAt: NORMAL_RENEWAL,
  expiresAt: '2028-02-16T10:00:00Z',
  memberAllowance: 5,
  observedPermitCount: 2,
  observedPermitDeadline: PERMIT_DEADLINE,
  treatment: 'ReviewedAllocation',
  reviewDigest: HEX64,
  consents: [
    { purpose: 'SourceBillingOwner', status: 'Accepted' },
    { purpose: 'DestinationBillingOwner', status: 'AwaitingConsent' },
    { purpose: 'ShopOwner', status: 'Stale' },
  ],
  blocker: 'OutstandingPermit',
  approvalState: null,
};

function dictText(dict: Dictionary, path: string): string {
  const raw = path.split('.').reduce<unknown>((node, key) => (node as Record<string, unknown>)[key], dict);
  if (typeof raw !== 'string') throw new Error(`Missing ${path}`);
  return raw;
}

export async function serveBlockedCoverageFixtures(page: Page) {
  const mutations: string[] = [];
  const problems: string[] = [];
  page.on('console', msg => {
    if (msg.type() === 'error') problems.push(msg.text());
  });
  page.on('pageerror', err => problems.push(err.message));

  await page.route('**/api/admin/**', route => {
    const req = route.request();
    const url = new URL(req.url());
    if (req.method() === 'POST' && url.pathname.endsWith(`/coverage-replacement-exceptions/${EXCEPTION_ID}/preview`)) {
      return route.fulfill({ json: BLOCKED_EXCEPTION_PREVIEW });
    }
    if (req.method() === 'POST' && url.pathname.endsWith(`/coverage-transfers/${TRANSFER_ID}/preview`)) {
      return route.fulfill({ json: BLOCKED_TRANSFER_REVIEW });
    }
    if (req.method() !== 'GET') {
      mutations.push(`${req.method()} ${url.pathname}`);
      return route.fulfill({ status: 403, json: { code: 'Fixture.UnexpectedMutation' } });
    }
    if (url.pathname === '/api/admin/auth/session') {
      return route.fulfill({ json: {
        adminId: 'c3333333-3333-4333-8333-333333333333',
        sessionId: 'c4444444-4444-4444-8444-444444444444',
        capabilities: ['support', 'licensing-manager'],
        accessExpiresAt: new Date(Date.now() + 300_000).toISOString(),
      } });
    }
    if (url.pathname === '/api/admin/auth/sign-in/context') return route.fulfill({ json: { requestToken: 'fixture-csrf' } });
    if (url.pathname.endsWith('/coverage-replacement-exceptions')) return route.fulfill({ json: BLOCKED_EXCEPTION_LIST });
    if (url.pathname.endsWith('/coverage-transfers')) return route.fulfill({ json: BLOCKED_TRANSFER_LIST });
    if (url.pathname.endsWith('/closures')) return route.fulfill({ json: [] });
    if (url.pathname.endsWith('/notifications')) {
      return route.fulfill({
        json: {
          schemaVersion: 1, accountId: ACCOUNT_ID, evaluatedAt: '2028-02-15T10:00:00Z',
          commercialIncluded: false, items: [], nextCursor: null,
        },
      });
    }
    if (url.pathname.endsWith('/device-permits')) {
      return route.fulfill({
        json: {
          accountId: ACCOUNT_ID, evaluatedAt: '2028-02-15T10:00:00Z',
          disconnectedQueues: 'Unknown', observedSince: '2028-02-15T10:00:00Z', devices: [],
        },
      });
    }
    if (url.pathname.endsWith('/status')) {
      return route.fulfill({ json: {
        evaluatedAt: '2028-02-15T10:00:00Z', nextCursor: null, items: [],
      } });
    }
    return route.fulfill({ status: 404, json: { code: 'Fixture.NotFound' } });
  });

  return { accountId: ACCOUNT_ID, mutations, problems, paidCutover: PAID_CUTOVER, permitDeadline: PERMIT_DEADLINE };
}

// eslint-disable-next-line max-lines-per-function -- Keep the blocked coverage journey on the same authenticated page.
export async function verifyBlockedCoveragePagesAt320px(
  page: Page,
  dict: Dictionary,
  locale: string,
  origin: string,
  screenshotDir?: (name: string) => string,
) {
  await page.setViewportSize({ width: 320, height: 900 });
  const fx = await serveBlockedCoverageFixtures(page);
  await serveChoices(page, [fx.accountId]);
  await page.goto(`${origin}/`);
  await page.getByTestId('console-language').click();
  await page.locator(`.adm-lang-option[data-lang="${locale}"]`).click();
  await expect(page.locator('html')).toHaveAttribute('lang', locale);

  // Reach /accounts via the narrow drawer, look up the account, then open the localized coverage-exception destination.
  await page.getByRole('button', { name: dictText(dict, 'console.shell.openNavigation') }).click();
  const nav = page.getByRole('navigation', { name: dictText(dict, 'console.shell.sections') });
  const accounts = nav.getByRole('button', { name: dictText(dict, 'console.nav.accounts'), exact: true });
  if (await accounts.getAttribute('aria-expanded') === 'false') {
    await accounts.click();
  }
  await nav.getByRole('link', { name: dictText(dict, 'console.landing.accountStatus') }).click();
  await expect(page).toHaveURL(/\/accounts$/);
  await selectFixture(page.locator('#status-account'), fx.accountId);
  await page.getByRole('button', { name: dictText(dict, 'resolution.account.readStatus') }).click();

  await page.getByRole('combobox', { name: dictText(dict, 'resolution.account.tabs.ariaLabel') }).selectOption('coverage');
  await expect(page.getByRole('heading', { level: 3, name: dictText(dict, 'resolution.coverageExceptions.title') })).toBeVisible();
  const excLink = page.getByTestId('provider-coverage-exceptions-link');
  await expect(excLink).toHaveText(dictText(dict, 'resolution.account.inspector.openCoverageExceptions'));
  await excLink.click();
  await expect(page).toHaveURL(new RegExp(`/accounts/${fx.accountId}/coverage-exceptions$`));

  const blockedState = dictText(dict, 'resolution.coverageExceptions.states.Blocked');
  await expect(page.getByTestId('exception-row-state')).toHaveText(blockedState);
  await page.getByTestId('exception-select').click();
  await expect(page.getByTestId('exception-preview')).toBeVisible();
  await expect(page.getByTestId('exception-receipt')).toHaveCount(0);
  await expect(page.getByTestId('exception-approval-form')).toHaveCount(0);
  await expect(page.getByTestId('exception-preview-state')).toHaveText(blockedState);
  await expect(page.getByTestId('exception-preview-pill')).toHaveText(blockedState);

  const blocking = page.getByTestId('exception-blocking');
  await expect(blocking).toContainText(dictText(dict, 'resolution.coverageExceptions.blockingHeading'));
  await expect(blocking).toContainText(dictText(dict, 'resolution.coverageExceptions.reasons.PaidCutoverElapsed'));
  await expect(blocking).toContainText(dictText(dict, 'resolution.coverageExceptions.reasons.ProposalStale'));
  await expect(blocking).toContainText('PaidCutoverElapsed');
  await expect(blocking).toContainText('ProposalStale');
  if (locale !== 'en-IN') {
    await expect(page.getByTestId('exception-row-state')).not.toHaveText('Blocked');
    await expect(page.getByTestId('exception-preview-pill')).not.toHaveText('Blocked');
    await expect(blocking).not.toContainText('Blocking conditions:');
  }
  await expect(page.getByTestId('exception-paid-cutover').locator('time')).toHaveAttribute('datetime', fx.paidCutover);
  await expect(page.getByTestId('exception-zone-note')).toContainText('Asia/Kolkata (IST, UTC+05:30)');
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
  if (screenshotDir) {
    await page.screenshot({ path: screenshotDir(`billing-navigation-blocked-exception-${locale}-320.png`), fullPage: true });
  }

  // Navigate back to /accounts (account & coverage tab preserved) and open the sibling coverage-transfers destination.
  await page.goBack();
  await expect(page).toHaveURL(new RegExp(`/accounts\\?account=${fx.accountId}&tab=coverage$`));
  await expect(page.getByRole('heading', { level: 3, name: dictText(dict, 'resolution.coverageTransfers.title') })).toBeVisible();
  const transferLink = page.getByTestId('provider-coverage-transfers-link');
  await expect(transferLink).toHaveText(dictText(dict, 'resolution.account.inspector.openCoverageTransfers'));
  await transferLink.click();
  await expect(page).toHaveURL(new RegExp(`/accounts/${fx.accountId}/coverage-transfers$`));

  await page.getByRole('link', { name: /North/ }).click();
  const blocker = page.getByTestId('transfer-blocker');
  await expect(blocker).toContainText(dictText(dict, 'resolution.coverageTransfers.reviewRequired'));
  await expect(blocker).toContainText(dictText(dict, 'resolution.coverageTransfers.reasons.OutstandingPermit'));
  await expect(blocker).toContainText('OutstandingPermit');
  await expect(blocker).not.toContainText('Outstanding Permit');
  const allocation = page.getByTestId('transfer-allocation');
  await expect(allocation).toContainText(dictText(dict, 'resolution.coverageTransfers.consentPurposes.SourceBillingOwner'));
  await expect(allocation).toContainText(dictText(dict, 'resolution.coverageTransfers.consentStatuses.AwaitingConsent'));
  await expect(page.getByTestId('transfer-permit-deadline').locator('time')).toHaveAttribute('datetime', fx.permitDeadline);
  await expect(page.getByTestId('transfer-zone-note')).toContainText('Asia/Kolkata (IST, UTC+05:30)');
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
  if (screenshotDir) {
    await page.screenshot({ path: screenshotDir(`billing-navigation-blocked-transfer-${locale}-320.png`), fullPage: true });
  }

  expect(fx.mutations).toEqual([]);
  expect(fx.problems).toEqual([]);
}
