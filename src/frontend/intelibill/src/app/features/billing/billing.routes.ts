import type { Routes } from '@angular/router';

export const billingRoutes: Routes = [
  {
    path: 'share/shop/:targetId',
    data: { kind: 'shop' },
    loadComponent: () => import('./pages/coverage-share.component').then(m => m.CoverageShareComponent),
  },
  {
    path: 'share/account/:targetId',
    data: { kind: 'account' },
    loadComponent: () => import('./pages/coverage-share.component').then(m => m.CoverageShareComponent),
  },
  {
    path: 'accounts/:accountId/subscriptions/:termId/transfers',
    loadComponent: () => import('./coverage/coverage-transfer-page.component').then(m => m.CoverageTransferPageComponent),
  },
  {
    path: 'accounts/:accountId/transfers',
    loadComponent: () => import('./coverage/coverage-transfer-page.component').then(m => m.CoverageTransferPageComponent),
  },
  {
    path: 'transfer-consent/:accountId/:shopId/:transferId',
    loadComponent: () => import('./coverage/coverage-transfer-page.component').then(m => m.CoverageTransferPageComponent),
  },
  {
    path: 'accounts/:accountId/subscriptions/:termId/early-replacements',
    loadComponent: () => import('./coverage-exceptions/coverage-exception-page.component').then(m => m.CoverageExceptionPageComponent),
  },
  {
    path: 'early-replacement-consent/:accountId/:shopId/:exceptionId',
    loadComponent: () => import('./coverage-exceptions/coverage-exception-page.component').then(m => m.CoverageExceptionPageComponent),
  },
  {
    path: 'accounts/:accountId/subscriptions/:termId/replacements',
    loadComponent: () => import('./coverage/coverage-replacement-page.component').then(m => m.CoverageReplacementPageComponent),
  },
  {
    path: 'replacement-consent/:accountId/:shopId/:replacementId',
    loadComponent: () => import('./coverage/coverage-replacement-page.component').then(m => m.CoverageReplacementPageComponent),
  },
  {
    path: 'accounts/:accountId/subscriptions/:termId/slots',
    loadComponent: () => import('./coverage/coverage-slot-page.component').then(m => m.CoverageSlotPageComponent),
  },
  {
    path: 'slot-consent/:accountId/:shopId/:assignmentId',
    loadComponent: () => import('./coverage/coverage-slot-page.component').then(m => m.CoverageSlotPageComponent),
  },
  {
    path: 'accounts/:accountId/orders',
    loadComponent: () => import('./pages/order-history.component').then(m => m.OrderHistoryComponent),
  },
  {
    path: 'accounts/:accountId/checkout',
    loadComponent: () => import('./checkout/checkout-page.component').then(m => m.CheckoutPageComponent),
  },
  {
    path: 'accounts/:accountId/refunds',
    loadComponent: () => import('./refunds/refund-requests-page.component').then(m => m.RefundRequestsPageComponent),
  },
  {
    path: 'trial',
    loadComponent: () => import('./trial/shop-trial-page.component').then(m => m.ShopTrialPageComponent),
  },
  {
    path: 'accounts/:accountId/ownership-transfer',
    loadComponent: () => import('./members/billing-ownership-transfer.component').then(m => m.BillingOwnershipTransferComponent),
  },
  {
    path: 'ownership-transfers/:transferId',
    loadComponent: () => import('./members/billing-ownership-transfer.component').then(m => m.BillingOwnershipTransferComponent),
  },
  {
    path: 'ownership-transfers',
    loadComponent: () => import('./members/billing-ownership-inbox.component').then(m => m.BillingOwnershipInboxComponent),
  },
  {
    path: 'status',
    loadComponent: () => import('./status/subscription-status-page.component').then((m) => m.SubscriptionStatusPageComponent),
  },
  {
    path: 'accounts/:accountId/status',
    loadComponent: () => import('./status/subscription-status-page.component').then((m) => m.SubscriptionStatusPageComponent),
  },
  {
    path: 'accounts/:accountId/coverage',
    loadComponent: () => import('./affiliations/account-coverage.component').then((m) => m.AccountCoverageComponent),
  },
  {
    path: 'consent/:accountId/:shopId/:requestId',
    loadComponent: () => import('./affiliations/owner-consent.component').then((m) => m.OwnerConsentComponent),
  },
  {
    path: 'invitations',
    loadComponent: () =>
      import('./members/billing-inbox.component').then((m) => m.BillingInboxComponent),
  },
  {
    path: 'accounts/:accountId/members',
    loadComponent: () =>
      import('./members/billing-members.component').then((m) => m.BillingMembersComponent),
  },
  {
    path: 'plans',
    loadComponent: () => import('./plans/billing-plans-page.component').then((m) => m.BillingPlansPageComponent),
  },
  {
    path: '',
    loadComponent: () =>
      import('./hub/subscription-hub-page.component').then((m) => m.SubscriptionHubPageComponent),
  },
];
