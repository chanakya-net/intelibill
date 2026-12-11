import { requiredValue } from '../../helpers/required-value';
import { expect, type Page, type Locator, type TestInfo, type Route } from '@playwright/test';
import { mockExternalRequests } from '../support/audit-page';
import {
  LINKED_SALE_ID,
  SHOP_ID,
  DEVICE_ID,
  summary,
  licenceHistoryReviewCaseDetail,
  OWNER_ID,
  licenceHistoryReviewHistoryEvidence,
} from './reconciliation-data.fixture';
import { installConsoleScenario, fulfillJson, visitConsole, closeMobileDetailIfOpen } from './reconciliation.helpers';
import type { ReconciliationCaseSummary } from '../../../src/app/features/sales/services/offline-reconciliation.models';

export async function resolveHeldInvoice(page: Page, resolveBodies: Record<string, unknown>[]) {
  // A held local invoice opens its own server case.
  await page.locator('[data-testid="rec-tab-browser"]').click();
  await page.locator('.queue-group.review').getByRole('button', { name: 'Open case' }).click();
  const detail = page.locator('.case-detail');
  await expect(detail).toBeVisible();
  await expect(page.locator('.case-row.selected')).toContainText('OFF-2026-27-0002');
  await expect(detail.locator('.linked-sale a')).toHaveAttribute('href', '/sales/sale-linked-001/print');

  await detail.locator('[data-testid="detail-tab-invoice"]').click();
  await expect(detail.locator('.snapshot-lines')).toContainText('Masala chai with a very long localized catalogue name');

  await detail.locator('[data-testid="detail-tab-audit"]').click();
  await expect(detail.locator('.people-list')).toContainText('Unknown user');
  await expect(detail.locator('.people-list')).toContainText('Not recorded');
  await expect(detail.locator('.event-list')).toContainText('Asked the cashier for the paper copy');

  await detail.locator('[data-testid="detail-tab-overview"]').click();

  await detail
    .locator('select.resolve-action-select')
    .selectOption({ label: 'Link to an existing sale' });
  const linkedSelect = detail.locator('select.linked-operation-select');
  await expect(linkedSelect).toBeVisible();
  await detail.locator('.resolve-submit-btn').click();
  await expect(detail.locator('.field-error')).toHaveCount(2);

  await detail.locator('.resolve-reason').fill('x'.repeat(501));
  await expect(detail.locator('.reason-count.over')).toContainText('501/500');
  await detail.locator('.resolve-reason').fill('Matched the paper copy to the posted sale.');
  const matchingLinkedOption = await linkedSelect
    .locator('option', { hasText: /OFF-2026-27-0002/ })
    .getAttribute('value');
  await linkedSelect.selectOption(requiredValue(matchingLinkedOption));

  const conflict = page.waitForResponse((response) => response.url().endsWith('/case-held/resolve'));
  await detail.locator('.resolve-submit-btn').click();
  await conflict;
  await expect(detail.locator('.resolve-message.error')).toContainText(
    'This case changed while you were looking at it. It has been reloaded',
  );
  await expect(detail.locator('.case-status')).toContainText('Open');

  const resolved = page.waitForResponse((response) => response.url().endsWith('/case-held/resolve'));
  await detail.locator('.resolve-submit-btn').click();
  await resolved;
  await expect(detail.locator('.resolve-message.success')).toContainText('The server updated this case.');
  await expect(detail.locator('.case-status')).toContainText('Resolved');
  await expect(detail.locator('.resolve-form')).toHaveCount(0);
  expect(resolveBodies).toHaveLength(2);
  expect(resolveBodies[0]).toMatchObject({ action: 'LinkExistingSale', expectedVersion: 7, linkedOperationId: LINKED_SALE_ID });
  expect(resolveBodies[1]).toMatchObject({ expectedVersion: 8 });
  expect(resolveBodies[1]['operationId']).not.toBe(resolveBodies[0]['operationId']);

  await closeMobileDetailIfOpen(page);
  await page.locator('.case-row', { hasText: 'OFF-2026-27-0005' }).locator('.case-open-btn').click();
  await expect(detail.locator('.quantity-cell.unresolved')).toContainText('2');
  await detail.locator('.close-detail-btn').click();
  await expect(detail).toHaveCount(0);

  const retried = page.waitForResponse((response) => response.url().includes('/api/sales/offline-sync'));
  await page.locator('[data-testid="rec-tab-browser"]').click();
  await page.locator('.queue-group.unsent .queue-row').getByRole('button', { name: /Retry invoice/ }).click();
  await retried;
  await expect(page.locator('.queue-group.unsent')).toHaveCount(0);
}

interface HistoryState {
  keyRestored: boolean;
  retryResolveAttempts: number;
}

export async function installHistoryRoutes(page: Page, state: HistoryState, resolveBodies: Record<string, unknown>[]) {
  await mockExternalRequests(page, {
    authenticated: true,
    locale: 'en-IN',
    localStorageEntries: { [`intelibill.offlineSales.deviceId.v1:${SHOP_ID}`]: DEVICE_ID },
  });

  const historyCases: ReconciliationCaseSummary[] = [
    summary('case-licence-history-review-retry', 'A/2627/000904', 'LicenseHistoryReview', 'OfflineLicenceHistory.EvidenceInvalid', {
      version: 3,
      message: 'The original offline licence evidence could not be verified.',
    }),
    summary('case-licence-history-review-link', 'A/2627/000905', 'LicenseHistoryReview', 'OfflineLicenceHistory.EvidenceMissing', {
      version: 4,
      message: 'The original offline licence evidence is missing.',
    }),
    summary('case-licence-history-review-legacy', 'A/2627/000903', 'ProvenanceReview', 'OfflineLicenceHistory.EvidenceUnsupported', {
      version: 2,
      message: 'The original offline licence evidence version is unsupported.',
    }),
  ];

  await page.route('**/api/offline-reconciliation**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());

    if (request.method() === 'GET' && url.pathname === '/api/offline-reconciliation') {
      await fulfillJson(route, {
        items: historyCases,
        page: 1,
        pageSize: 20,
        totalCount: historyCases.length,
        unresolvedCount: historyCases.length,
      });
      return;
    }

    const resolveMatch = url.pathname.match(/^\/api\/offline-reconciliation\/([^/]+)\/resolve$/);
    if (request.method() === 'POST' && resolveMatch) {
      const body = request.postDataJSON() as Record<string, unknown>;
      resolveBodies.push(body);
      if (resolveMatch[1] === 'case-licence-history-review-retry') {
        state.retryResolveAttempts += 1;
        if (state.retryResolveAttempts === 1) {
          await fulfillJson(route, { title: 'Reconciliation.CaseVersionConflict', status: 409 }, 409);
          return;
        }
        return resolveRetry(route, body);
      }
      if (resolveMatch[1] === 'case-licence-history-review-link') {
        return resolveLink(route, body);
      }
    }

    const detailMatch = url.pathname.match(/^\/api\/offline-reconciliation\/([^/]+)$/);
    const caseId = request.method() === 'GET' ? detailMatch?.[1] : undefined;
    return serveHistoryCase(route, caseId, state);
  });
}

async function resolveRetry(route: Route, body: Record<string, unknown>) {
  await fulfillJson(
    route,
    licenceHistoryReviewCaseDetail('case-licence-history-review-retry', {
      version: 6,
      status: 'Resolved',
      saleId: 'sale-retried-904',
      resolution: 'RetryHistoricalLease',
      resolutionReason: String(body['reason'] ?? ''),
      resolvedAt: '2027-02-01T12:15:00.000Z',
      resolvedBy: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
      availableActions: [],
      events: [
        {
          action: 'RetryHistoricalLease',
          fromStatus: 'Open',
          toStatus: 'Resolved',
          actor: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
          reason: String(body['reason'] ?? ''),
          linkedOperationId: null,
          occurredAt: '2027-02-01T12:15:00.000Z',
        },
      ],
      licenceHistory: {
        ...licenceHistoryReviewHistoryEvidence(true, false, true),
        retryEligible: false,
      },
    }),
  );
}

async function resolveLink(route: Route, body: Record<string, unknown>) {
  await fulfillJson(
    route,
    licenceHistoryReviewCaseDetail('case-licence-history-review-link', {
      version: 5,
      status: 'Resolved',
      saleId: LINKED_SALE_ID,
      linkedOperationId: LINKED_SALE_ID,
      resolution: 'LinkExistingSale',
      resolutionReason: String(body['reason'] ?? ''),
      resolvedAt: '2027-02-01T12:20:00.000Z',
      resolvedBy: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
      availableActions: [],
      linkCandidates: [],
      events: [
        {
          action: 'LinkExistingSale',
          fromStatus: 'Open',
          toStatus: 'Resolved',
          actor: { userId: OWNER_ID, displayName: 'UI Audit Owner' },
          reason: String(body['reason'] ?? ''),
          linkedOperationId: LINKED_SALE_ID,
          occurredAt: '2027-02-01T12:20:00.000Z',
        },
      ],
      licenceHistory: {
        ...licenceHistoryReviewHistoryEvidence(false, false, true),
        currentReasonCode: 'OfflineLicenceHistory.EvidenceMissing',
        currentSubreason: 'EvidenceMissingOnAnchoredLease',
        linkEligible: false,
      },
    }),
  );
}

async function serveHistoryCase(route: Route, id: string | undefined, { retryResolveAttempts, keyRestored }: HistoryState) {
  if (id === 'case-licence-history-review-retry') {
    const ver = retryResolveAttempts > 0 ? 5 : keyRestored ? 4 : 3;
    await fulfillJson(
      route,
      licenceHistoryReviewCaseDetail(id, {
        version: ver,
        availableActions: keyRestored ? ['RetryHistoricalLease', 'Escalate'] : ['Escalate'],
        licenceHistory: licenceHistoryReviewHistoryEvidence(keyRestored, false, true),
      }),
    );
    return;
  }
  if (id === 'case-licence-history-review-link') {
    await fulfillJson(
      route,
      licenceHistoryReviewCaseDetail(id, {
        version: 4,
        invoiceNumber: 'A/2627/000905',
        reasonCodes: ['OfflineLicenceHistory.EvidenceMissing'],
        availableActions: ['LinkExistingSale', 'Escalate'],
        linkCandidates: [
          {
            operationId: LINKED_SALE_ID,
            kind: 'Sale',
            label: 'A/2627/000905',
            quantity: null,
            occurredAt: '2027-01-31T12:15:00.000Z',
          },
        ],
        licenceHistory: {
          ...licenceHistoryReviewHistoryEvidence(false, true, true),
          currentReasonCode: 'OfflineLicenceHistory.EvidenceMissing',
          currentSubreason: 'EvidenceMissingOnAnchoredLease',
        },
      }),
    );
    return;
  }
  if (id === 'case-licence-history-review-legacy') {
    await fulfillJson(
      route,
      licenceHistoryReviewCaseDetail(id, {
        version: 2,
        issueType: 'ProvenanceReview',
        invoiceNumber: 'A/2627/000903',
        reasonCodes: ['OfflineLicenceHistory.EvidenceUnsupported'],
        availableActions: ['Escalate'],
        licenceHistory: {
          ...licenceHistoryReviewHistoryEvidence(false, false, false),
          currentReasonCode: 'OfflineLicenceHistory.EvidenceUnsupported',
          currentSubreason: 'EvidenceVersionUnsupported',
          observations: [],
        },
      }),
    );
    return;
  }
  await route.fulfill({ status: 404, contentType: 'application/json', body: '{}' });
}

export async function checkHeldHistory(page: Page, testInfo: TestInfo, screenshotDir: string | undefined) {
  await visitConsole(page);
  await expect(page.locator('.case-row')).toHaveCount(3);
  await expect(page.locator('.cases-table')).toContainText('Licence history review');
  await expect(page.locator('.cases-table')).toContainText('Offline licence evidence could not be verified');

  // 1. Open held LicenseHistoryReview case: original conflict shown, only Escalate offered, no raw tokens/codes.
  await page.locator('.case-row', { hasText: 'A/2627/000904' }).locator('.case-open-btn').click();
  const detail = page.locator('.case-detail');
  await expect(detail.locator('.licence-history')).toBeVisible();
  await expect(detail.locator('.licence-history-current-reason')).toContainText(
    'Offline licence evidence could not be verified',
  );
  await expect(detail.locator('.licence-history-current-subreason')).toContainText(
    'The archived signing key is currently unavailable for verification.',
  );
  await expect(detail.locator('.observation-item')).toHaveCount(1);
  await expect(detail.locator('.licence-history')).toContainText('permit-904-claimed');
  await expect(detail.locator('.licence-history')).toContainText('key-2027-01');
  await expect(detail).not.toContainText('OfflineLicenceHistory.');
  await expect(detail).not.toContainText('VerificationKeyUnavailable');
  await expect(detail).not.toContainText('signedPermit');
  await expect(detail.locator('input[name="invoiceNumber"], input[name="soldAt"]')).toHaveCount(0);

  const actionOptions = detail.locator(
    'select.resolve-action-select option:not([value$="null"])',
  );
  await expect(actionOptions).toHaveCount(1);
  await expect(actionOptions).toHaveText('Escalate');

  if (screenshotDir) {
    await page.screenshot({
      path: `${screenshotDir}/licence-history-review-${testInfo.project.name}-held.png`,
      fullPage: true,
    });
  }
  return detail;
}

export async function retryLicenceHistory(
  page: Page,
  testInfo: TestInfo,
  screenshotDir: string | undefined,
  detail: Locator,
  resolveBodies: Record<string, unknown>[],
) {
  await detail.locator('.reload-licence-history-btn').click();
  await expect(detail.locator('.licence-history-current-reason')).toContainText(
    'Original offline licence evidence is verified',
  );
  await expect(detail.locator('.licence-history-outcome')).toContainText(
    'Original historical proof verified; posting under the original number is available',
  );

  await detail
    .locator('select.resolve-action-select')
    .selectOption({ label: 'Post under the original invoice number' });
  await detail.locator('.resolve-reason').fill('Archived signing key restored; original proof verified.');

  const conflict = page.waitForResponse((r) => r.url().endsWith('/case-licence-history-review-retry/resolve'));
  await detail.locator('.resolve-submit-btn').click();
  await conflict;
  await expect(detail.locator('.resolve-message.error')).toContainText('This case changed while you were looking at it.');
  await expect(detail.locator('.case-status')).toContainText('Open');

  const okRetry = page.waitForResponse((r) => r.url().endsWith('/case-licence-history-review-retry/resolve'));
  await detail.locator('.resolve-submit-btn').click();
  await okRetry;
  await expect(detail.locator('.case-status')).toContainText('Resolved');
  await detail.locator('[data-testid="detail-tab-audit"]').click();
  await expect(detail.locator('.event-list')).toContainText('Archived signing key restored; original proof verified.');
  await expect(detail.locator('.detail-invoice')).toContainText('A/2627/000904');
  expect(resolveBodies[0]).toMatchObject({ action: 'RetryHistoricalLease', expectedVersion: 4 });
  expect(resolveBodies[1]).toMatchObject({ action: 'RetryHistoricalLease', expectedVersion: 5 });
  expect(resolveBodies[1]['operationId']).not.toBe(resolveBodies[0]['operationId']);

  if (screenshotDir) {
    await page.screenshot({
      path: `${screenshotDir}/licence-history-review-${testInfo.project.name}-resolved.png`,
      fullPage: true,
    });
  }
}

export async function linkAndCheckLegacyCase(page: Page, detail: Locator, resolveBodies: Record<string, unknown>[]) {
  // 3. Exact posted sale match case -> select server candidate and resolve via LinkExistingSale.
  await closeMobileDetailIfOpen(page);
  await page.locator('.case-row', { hasText: 'A/2627/000905' }).locator('.case-open-btn').click();
  await expect(detail.locator('.licence-history-outcome')).toContainText(
    'Matching posted sale found; linking is available',
  );
  await detail
    .locator('select.resolve-action-select')
    .selectOption({ label: 'Link to an existing sale' });
  const linkedSelect = detail.locator('select.linked-operation-select');
  const matchingLinkedOption = await linkedSelect
    .locator('option', { hasText: /Invoice A\/2627\/000905/ })
    .getAttribute('value');
  await linkedSelect.selectOption(requiredValue(matchingLinkedOption));
  await detail.locator('.resolve-reason').fill('Matched exact posted offline sale.');
  const okLink = page.waitForResponse((r) => r.url().endsWith('/case-licence-history-review-link/resolve'));
  await detail.locator('.resolve-submit-btn').click();
  await okLink;
  await expect(detail.locator('.case-status')).toContainText('Resolved');
  expect(resolveBodies[2]).toMatchObject({
    action: 'LinkExistingSale',
    expectedVersion: 4,
    linkedOperationId: LINKED_SALE_ID,
  });

  // 4. Legacy #903 ProvenanceReview case without stored observations renders translated unknown note safely.
  await closeMobileDetailIfOpen(page);
  await page.locator('.case-row', { hasText: 'A/2627/000903' }).locator('.case-open-btn').click();
  await expect(detail.locator('.observations-unknown')).toContainText(
    'Detailed conflict observations were not recorded when this earlier case was opened.',
  );
}

export async function checkStaffHistory(page: Page) {
  // Staff viewer sees no recovery import box and only Escalate on own open licence history case.
  await installConsoleScenario(page, { role: 'Staff' });
  await page.route('**/api/offline-reconciliation**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    if (request.method() === 'GET' && url.pathname === '/api/offline-reconciliation') {
      await fulfillJson(route, {
        items: [
          summary(
            'case-licence-history-review-staff',
            'A/2627/000910',
            'LicenseHistoryReview',
            'OfflineLicenceHistory.OutsidePermitWindow'
          ),
        ],
        page: 1,
        pageSize: 20,
        totalCount: 1,
        unresolvedCount: 1,
      });
      return;
    }
    if (request.method() === 'GET' && url.pathname === '/api/offline-reconciliation/case-licence-history-review-staff') {
      await fulfillJson(
        route,
        licenceHistoryReviewCaseDetail('case-licence-history-review-staff', {
          invoiceNumber: 'A/2627/000910',
          reasonCodes: ['OfflineLicenceHistory.OutsidePermitWindow'],
          availableActions: ['Escalate'],
          licenceHistory: {
            ...licenceHistoryReviewHistoryEvidence(false, false, true),
            currentReasonCode: 'OfflineLicenceHistory.OutsidePermitWindow',
            currentSubreason: 'SoldAtAtOrAfterPermitEnd',
          },
        }),
      );
      return;
    }
    await route.fulfill({ status: 404, contentType: 'application/json', body: '{}' });
  });

  await visitConsole(page);
  await expect(page.locator('.import-box')).toHaveCount(0);
  await page.locator('.case-row').first().locator('.case-open-btn').click();
  await expect(page.locator('.case-detail .licence-history')).toBeVisible();
  const staffActionOptions = page.locator(
    '.case-detail select.resolve-action-select option:not([value$="null"])',
  );
  await expect(staffActionOptions).toHaveCount(1);
  await expect(staffActionOptions).toHaveText('Escalate');
}
