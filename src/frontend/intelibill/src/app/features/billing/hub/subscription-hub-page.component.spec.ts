import { provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { EMPTY, of } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import en from '../../../../../public/assets/i18n/en-IN.json';
import { AuthService } from '../../../core/auth/auth.service';
import { LocalizationService } from '../../../core/i18n/localization.service';
import { BillingPlansService } from '../plans/billing-plans.service';
import type { BillingAccount } from '../services/billing-account.models';
import { BillingAccountService } from '../services/billing-account.service';
import { BillingRealtime } from '../services/billing-realtime.service';
import { ShopSubscriptionCueService } from '../status/shop-subscription-cue.service';
import type { ShopSubscriptionStatus, SubscriptionTermStatus } from '../status/subscription-status.models';
import { SubscriptionStatusService } from '../status/subscription-status.service';
import { ShopTrialService } from '../trial/shop-trial.service';
import { SubscriptionHubPageComponent } from './subscription-hub-page.component';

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

describe('SubscriptionHubPageComponent', () => {
  afterEach(() => TestBed.resetTestingModule());

  function renderHub(options: {
    role?: 'Owner' | 'Manager' | 'Staff';
    accounts?: readonly BillingAccount[];
    shopStatus?: ShopSubscriptionStatus;
    queryParams?: Record<string, string>;
  } = {}) {
    const role = options.role ?? 'Owner';
    const session = signal({
      user: { id: 'u1' },
      activeShopId: shopA,
      shops: [{ shopId: shopA, shopName: 'Sharma Kirana Store', role, isDefault: true, lastUsedAt: null }],
    });
    const listAccounts = vi.fn(() => of(options.accounts ?? []));
    const shopStatusSpy = vi.fn(() => of(options.shopStatus ?? statusFixture()));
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
        { provide: BillingRealtime, useValue: { watch: () => EMPTY } },
        { provide: BillingPlansService, useValue: { list: () => of({ items: [], nextCursor: null }) } },
        { provide: ShopTrialService, useValue: { preview: () => EMPTY } },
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

    const fixture = TestBed.createComponent(SubscriptionHubPageComponent);
    fixture.detectChanges();
    return { fixture, page: fixture.nativeElement as HTMLElement, listAccounts, shopStatusSpy, syncFromStatus };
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
});
