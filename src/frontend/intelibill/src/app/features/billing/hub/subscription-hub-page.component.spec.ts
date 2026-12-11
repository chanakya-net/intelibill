import { provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { EMPTY, Subject, of } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import en from '../../../../../public/assets/i18n/en-IN.json';
import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { stubMemoryStorage } from '../billing.test-utils';
import { BillingPlansService, type PublishedPlan } from '../plans/billing-plans.service';
import type { BillingAccount } from '../services/billing-account.models';
import { BillingAccountService } from '../services/billing-account.service';
import { BillingRealtime, type BillingInvalidation } from '../services/billing-realtime.service';
import { ShopSubscriptionCueService } from '../status/shop-subscription-cue.service';
import type { ShopSubscriptionStatus, SubscriptionTermStatus } from '../status/subscription-status.models';
import { SubscriptionStatusService } from '../status/subscription-status.service';
import { ShopTrialService, type TrialPreview } from '../trial/shop-trial.service';
import { SubscriptionHubPageComponent } from './subscription-hub-page.component';
import { requiredValue } from '../../../../../tests/helpers/required-value';

const shopA = '11111111-1111-4111-8111-111111111111';
const accountA = '33333333-3333-4333-8333-333333333333';

const trialTerm: SubscriptionTermStatus = {
  termId: '44444444-4444-4444-8444-444444444444',
  state: 'Active',
  evidenceState: 'Complete',
  basis: 'Trial',
  billingPeriod: null,
  timeZone: 'Asia/Kolkata',
  startsAt: '2026-12-01T03:15:55.115983Z',
  paidThrough: '2026-12-15T03:15:55.115983Z',
  graceEndsAt: null,
  accessEndsAt: '2026-12-15T03:15:55.115983Z',
  nextDeadline: '2026-12-15T03:15:55.115983Z',
  nextPeriodEndsAt: null,
  coverageMode: 'Independent',
  purchasedCapacity: 1,
  memberAllowance: 2,
  sourceReference: null,
  developmentFixture: false,
  commercial: null,
};

function statusFixture(overrides: Partial<ShopSubscriptionStatus> = {}): ShopSubscriptionStatus {
  return {
    schemaVersion: 1,
    shopId: shopA,
    evaluatedAt: '2026-12-01T06:46:00Z',
    state: 'Active',
    term: trialTerm,
    accountId: accountA,
    observeOnly: true,
    entitlementSynchronization: 'NotAvailable',
    paymentVerification: 'NotAvailable',
    ...overrides,
  };
}

const sampleAccount: BillingAccount = {
  accountId: accountA,
  name: 'Sharma Traders',
  reference: 'ACC-8M7P-K9V2',
  role: 'Owner',
  createdAt: '2026-12-01T00:00:00Z',
};

function trialPreviewFixture(overrides: Partial<TrialPreview> = {}): TrialPreview {
  return {
    shopId: shopA,
    policy: {
      policyId: '55555555-5555-4555-8555-555555555555',
      policyRevision: 1,
      termsVersion: '2026-12-01',
      memberCap: 1,
      accountTrialCap: 3,
      developmentFixture: false,
    },
    eligible: true,
    reason: null,
    prospectiveEnd: '2026-12-15T03:15:55.115983Z',
    activeMembers: 1,
    ...overrides,
  };
}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('SubscriptionHubPageComponent', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    TestBed.resetTestingModule();
  });

  function renderHub(options: {
    role?: 'Owner' | 'Manager' | 'Staff';
    accounts?: readonly BillingAccount[];
    plans?: readonly PublishedPlan[];
    shopStatus?: ShopSubscriptionStatus;
    shopStatusProvider?: () => ShopSubscriptionStatus;
    trialPreviewProvider?: () => TrialPreview;
    realtime$?: Subject<BillingInvalidation>;
    queryParams?: Record<string, string>;
  } = {}) {
    stubMemoryStorage();
    const role = options.role ?? 'Owner';
    const session = signal({
      user: { id: 'u1' },
      activeShopId: shopA,
      shops: [{ shopId: shopA, shopName: 'Sharma Kirana Store', role, isDefault: true, lastUsedAt: null }],
    });
    const listAccounts = vi.fn(() => of(options.accounts ?? []));
    const shopStatusSpy = vi.fn(
      () => of(options.shopStatusProvider ? options.shopStatusProvider() : (options.shopStatus ?? statusFixture()))
    );
    const previewTrialSpy = vi.fn(() =>
      options.trialPreviewProvider ? of(options.trialPreviewProvider()) : EMPTY,
    );
    const syncFromStatus = vi.fn();

    TestBed.configureTestingModule({
      imports: [
        SubscriptionHubPageComponent,
        TranslocoTestingModule.forRoot({
          langs: { 'en-IN': en },
          translocoConfig: { availableLangs: ['en-IN'], defaultLang: 'en-IN' },
          preloadLangs: true,
        }),
      ],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: { queryParamMap: convertToParamMap(options.queryParams ?? {}) },
            queryParamMap: of(convertToParamMap(options.queryParams ?? {})),
          },
        },
        { provide: LocalizationService, useValue: { currentLanguage: signal('en-IN') } },
        { provide: AuthService, useValue: { session } },
        { provide: BillingAccountService, useValue: { list: listAccounts } },
        { provide: BillingRealtime, useValue: { watch: () => options.realtime$ ?? EMPTY } },
        {
          provide: BillingPlansService,
          useValue: { list: () => of({ items: options.plans ?? [], nextCursor: null }) },
        },
        { provide: ShopTrialService, useValue: { preview: previewTrialSpy } },
        { provide: ShopSubscriptionCueService, useValue: { syncFromStatus } },
        {
          provide: SubscriptionStatusService,
          useValue: {
            shop: shopStatusSpy,
            tradingAuthority: () => EMPTY,
          },
        },
      ],
    });

    TestBed.inject(ShopContextService).initialize({ userId: 'u1', shopId: shopA });

    const fixture = TestBed.createComponent(SubscriptionHubPageComponent);
    fixture.detectChanges();
    fixture.detectChanges();
    return {
      fixture,
      page: fixture.nativeElement as HTMLElement,
      listAccounts,
      shopStatusSpy,
      previewTrialSpy,
      syncFromStatus,
    };
  }

  it('starts an owner with no billing account on Step 1 (Billing account)', () => {
    const { page } = renderHub({
      role: 'Owner',
      accounts: [],
      shopStatus: statusFixture({ state: 'PendingActivation', term: null, accountId: null }),
    });

    expect(page.querySelector('[data-testid="subscription-step-tabs"]')).not.toBeNull();
    expect(page.querySelector('[data-testid="hub-tab-account"]')?.getAttribute('aria-selected')).toBe('true');
    expect(page.querySelector('[data-testid="billing-account-form"]')).not.toBeNull();
  });

  it('opens Step 4 with plain-English trial summary and What happens next timeline when trial is active', () => {
    const { page, syncFromStatus } = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatus: statusFixture(),
    });

    expect(page.querySelector('[data-testid="hub-tab-status"]')?.getAttribute('aria-selected')).toBe('true');
    const timeline = page.querySelector('[data-testid="what-happens-next"]');
    expect(timeline?.textContent).toContain('What happens next');
    expect(timeline?.textContent).toContain('Everything works. Sell, buy stock and see reports as usual.');
    expect(timeline?.textContent).toContain('unused trial time is not added');
    expect(timeline?.textContent).toContain('no grace period');
    // Technical details & closure stay collapsed by default
    const details = page.querySelector<HTMLDetailsElement>('[data-testid="technical-details"]');
    expect(details?.open).toBe(false);
    expect(syncFromStatus).toHaveBeenCalledTimes(1);
  });

  it('hides commercial tabs and never queries billing accounts for ordinary Staff', () => {
    const { page, listAccounts } = renderHub({
      role: 'Staff',
      accounts: [sampleAccount],
      shopStatus: statusFixture(),
    });

    expect(listAccounts).not.toHaveBeenCalled();
    expect(page.querySelector('[data-testid="subscription-step-tabs"]')).toBeNull();
    expect(page.querySelector('[data-testid="billing-orders-link"]')).toBeNull();
    expect(page.querySelector('[data-testid="what-happens-next"]')).not.toBeNull();
  });

  it('reloads trial preview and renders trial controls when shop linking completes on Step 3', () => {
    let linked = false;
    const realtime$ = new Subject<BillingInvalidation>();

    const { fixture, page, previewTrialSpy } = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      queryParams: { tab: 'plans' },
      realtime$,
      shopStatusProvider: () =>
        statusFixture({
          state: 'PendingActivation',
          term: null,
          accountId: linked ? accountA : null,
        }),
      trialPreviewProvider: () =>
        linked
          ? trialPreviewFixture()
          : trialPreviewFixture({ eligible: false, reason: 'AffiliationRequired' }),
    });

    expect(previewTrialSpy).toHaveBeenCalledTimes(1);
    expect(page.querySelector('[data-testid="hub-trial-ineligible"]')).not.toBeNull();
    expect(page.querySelector('[data-testid="hub-trial-terms-check"]')).toBeNull();
    expect(page.querySelector('[data-testid="hub-start-trial-btn"]')).toBeNull();

    linked = true;
    realtime$.next({ catalogue: false, account: true });
    fixture.detectChanges();
    fixture.detectChanges();

    expect(previewTrialSpy).toHaveBeenCalledTimes(2);
    expect(page.querySelector('[data-testid="hub-trial-ineligible"]')).toBeNull();
    expect(page.querySelector('[data-testid="hub-trial-terms-check"]')).not.toBeNull();
    expect(page.querySelector('[data-testid="hub-start-trial-btn"]')).not.toBeNull();
  });

  it('waits for async affiliation delivery after Step 2 handoff and loads eligible trial controls once linked', () => {
    vi.useFakeTimers();
    let statusCalls = 0;

    const { fixture, page, previewTrialSpy } = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatusProvider: () => {
        statusCalls += 1;
        return statusFixture({
          state: 'PendingActivation',
          term: null,
          accountId: statusCalls >= 3 ? accountA : null,
        });
      },
      trialPreviewProvider: () => trialPreviewFixture(),
    });

    // Starts on Step 2 (unlinked). Simulate Step 2 completing consent acceptance.
    expect(page.querySelector('[data-testid="hub-tab-permission"]')?.getAttribute('aria-selected')).toBe('true');
    (fixture.componentInstance as unknown as { onShopLinked(): void }).onShopLinked();
    fixture.detectChanges();

    // Still awaiting async delivery: should not flash AffiliationRequired or query preview prematurely.
    expect(page.querySelector('[data-testid="hub-tab-plans"]')?.getAttribute('aria-selected')).toBe('true');
    expect(previewTrialSpy).not.toHaveBeenCalled();
    expect(page.querySelector('[data-testid="hub-trial-ineligible"]')).toBeNull();

    vi.advanceTimersByTime(1000);
    fixture.detectChanges();
    fixture.detectChanges();

    expect(previewTrialSpy).toHaveBeenCalledTimes(1);
    expect(page.querySelector('[data-testid="hub-trial-terms-check"]')).not.toBeNull();
    expect(page.querySelector('[data-testid="hub-start-trial-btn"]')).not.toBeNull();
  });

  it('refreshes trial preview when Check again is clicked on Step 3', () => {
    const { fixture, page, previewTrialSpy } = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatus: statusFixture({ state: 'PendingActivation', term: null, accountId: accountA }),
      trialPreviewProvider: () => trialPreviewFixture(),
    });

    expect(page.querySelector('[data-testid="hub-tab-plans"]')?.getAttribute('aria-selected')).toBe('true');
    expect(previewTrialSpy).toHaveBeenCalledTimes(1);

    page.querySelector<HTMLButtonElement>('[data-testid="status-retry"]')?.click();
    fixture.detectChanges();
    fixture.detectChanges();

    expect(previewTrialSpy).toHaveBeenCalledTimes(2);
  });

  it('uses singular staff limit copy for cap 1 and plural copy for cap 3 on plans and status steps', () => {
    const planFixture = (planId: string, membersPerShop: number): PublishedPlan => ({
      planId,
      versionId: `${planId}-v1`,
      versionNumber: 1,
      kind: 'single-shop',
      name: `Plan ${membersPerShop}`,
      monthlyPricePaise: 49900,
      annualPricePaise: 499900,
      includedShops: 1,
      membersPerShop,
      extraShopsOffered: false,
      extraShopMonthlyPricePaise: null,
      extraShopAnnualPricePaise: null,
      customerTermsVersion: '2026-12-01',
      refundPolicyVersion: '2026-12-01',
      eligiblePaidGraceDays: 7,
      billingTimeZone: 'Asia/Kolkata',
      developmentFixture: false,
      trialPolicy: {
        versionNumber: 1,
        durationDays: 14,
        activeMemberCap: membersPerShop,
        maxConcurrentTrialShops: 1,
        trialTermsVersion: '2026-12-01',
      },
    });

    const singleCapPlans = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      plans: [planFixture('plan-solo', 1), planFixture('plan-team', 3)],
      shopStatus: statusFixture({ state: 'PendingActivation', term: null, accountId: accountA }),
      trialPreviewProvider: () => trialPreviewFixture(),
    });
    expect(singleCapPlans.page.textContent).toContain('1 member');
    expect(singleCapPlans.page.textContent).not.toContain('Up to 1 members');
    expect(singleCapPlans.page.textContent).toContain('1 member per shop');
    expect(singleCapPlans.page.textContent).toContain('Up to 3 members per shop');
    TestBed.resetTestingModule();

    const multiCapPlans = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatus: statusFixture({ state: 'PendingActivation', term: null, accountId: accountA }),
      trialPreviewProvider: () =>
        trialPreviewFixture({
          policy: { ...requiredValue(trialPreviewFixture().policy), memberCap: 3 },
        }),
    });
    expect(multiCapPlans.page.textContent).toContain('Up to 3 members');
    TestBed.resetTestingModule();

    const singleAllowanceStatus = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatus: statusFixture({ term: { ...trialTerm, memberAllowance: 1 } }),
    });
    expect(singleAllowanceStatus.page.textContent).toContain('1 member');
    expect(singleAllowanceStatus.page.textContent).not.toContain('Up to 1 members');
    TestBed.resetTestingModule();

    const multiAllowanceStatus = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatus: statusFixture({ term: { ...trialTerm, memberAllowance: 3 } }),
    });
    expect(multiAllowanceStatus.page.textContent).toContain('Up to 3 members');
  });

  it('clearly distinguishes observe-only and enforced state on the status step', () => {
    const observeOnly = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatus: statusFixture({ observeOnly: true }),
    });
    expect(observeOnly.page.querySelector('[data-testid="hub-enforcement-mode"]')?.textContent?.trim())
      .toBe('Observe-only');
    TestBed.resetTestingModule();

    const enforced = renderHub({
      role: 'Owner',
      accounts: [sampleAccount],
      shopStatus: statusFixture({
        observeOnly: false,
        synchronization: {
          state: 'Applied',
          delivery: 'Acknowledged',
          savedAccountRevision: 1,
          savedShopRevision: 2,
          savedVerifiedAt: '2026-12-01T06:40:00Z',
          appliedAccountRevision: 1,
          appliedShopRevision: 2,
          lastSynchronizedAt: '2026-12-01T06:45:00Z',
          attention: null,
          enforcementActivatedAt: '2026-12-01T06:45:00Z',
        },
      }),
    });
    expect(enforced.page.querySelector('[data-testid="hub-enforcement-mode"]')?.textContent?.trim())
      .toBe('Enforced');
    expect(enforced.page.querySelector('[data-testid="sync-enforcement"]')?.textContent?.trim())
      .toBe('Enforced');
    expect(enforced.page.querySelector('[data-testid="sync-enforcement-activated-at"]')?.textContent?.trim())
      .toBe('1 Dec 2026, 12:15:00 IST');
  });
});
