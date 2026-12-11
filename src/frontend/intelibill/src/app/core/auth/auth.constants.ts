import { environment } from '../../../environments/environment';

export const API_BASE_URL = environment.apiBaseUrl;
export const HUB_BASE_URL = environment.hubBaseUrl;

export const AUTH_ENDPOINTS = {
  requestEmailEnrollment: `${API_BASE_URL}/auth/enrollment/email/request`,
  confirmEmailEnrollment: `${API_BASE_URL}/auth/enrollment/email/confirm`,
  reauthenticate: `${API_BASE_URL}/auth/reauthenticate`,
  requestEmailChange: `${API_BASE_URL}/auth/email-change/request`,
  confirmEmailChange: `${API_BASE_URL}/auth/email-change/confirm`,
  signInMethods: `${API_BASE_URL}/auth/sign-in-methods`,
  phoneAvailability: `${API_BASE_URL}/auth/phone/availability`,
  requestPhoneEnrollment: `${API_BASE_URL}/auth/phone/enrollment/request`,
  confirmPhoneEnrollment: `${API_BASE_URL}/auth/phone/enrollment/confirm`,
  requestPhoneLogin: `${API_BASE_URL}/auth/phone/login/request`,
  confirmPhoneLogin: `${API_BASE_URL}/auth/phone/login/confirm`,
  requestPhoneChange: `${API_BASE_URL}/auth/phone/change/request`,
  confirmPhoneChange: `${API_BASE_URL}/auth/phone/change/confirm`,
  login: `${API_BASE_URL}/auth/login`,
  refreshToken: `${API_BASE_URL}/auth/token/refresh`,
  revokeToken: `${API_BASE_URL}/auth/token/revoke`,
  requestPasswordReset: `${API_BASE_URL}/auth/password-reset/request`,
  confirmPasswordReset: `${API_BASE_URL}/auth/password-reset/confirm`,
} as const;

export const SHOP_ENDPOINTS = {
  me: `${API_BASE_URL}/shops/me`,
  create: `${API_BASE_URL}/shops`,
  gstLookup: `${API_BASE_URL}/shops/gst-lookup`,
  // Moves this device into another of the caller's shops. Distinct from `setDefault`, which only
  // stores a preference and moves no device.
  switch: `${API_BASE_URL}/shops/switch`,
  setDefault: `${API_BASE_URL}/shops/default`,
  details: (shopId: string) => `${API_BASE_URL}/shops/${shopId}`,
  update: (shopId: string) => `${API_BASE_URL}/shops/${shopId}`,
  bankDetails: (shopId: string) => `${API_BASE_URL}/shops/${shopId}/bank-details`,
  setup: (shopId: string) => `${API_BASE_URL}/shops/${shopId}/setup`,
  taxProfile: (shopId: string) => `${API_BASE_URL}/shops/${shopId}/tax-profile`,
  offlineCutover: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/tax-profile/offline-cutover`,
  gstApprovalPending: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-approval/pending`,
  approveItemGst: (shopId: string, itemId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-approval/items/${encodeURIComponent(itemId)}`,
  approveServiceGst: (shopId: string, serviceId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-approval/services/${encodeURIComponent(serviceId)}`,
  gstCatalogueScans: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-catalogue-preparation/scans`,
  gstCatalogueLatestScan: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-catalogue-preparation/scans/latest`,
  gstCatalogueScan: (shopId: string, scanId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-catalogue-preparation/scans/${encodeURIComponent(scanId)}`,
  gstCatalogueScanRetry: (shopId: string, scanId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-catalogue-preparation/scans/${encodeURIComponent(scanId)}/retry`,
  gstCataloguePreviewApply: (shopId: string, scanId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-catalogue-preparation/scans/${encodeURIComponent(scanId)}/preview-apply`,
  gstCatalogueBulkApply: (shopId: string, scanId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-catalogue-preparation/scans/${encodeURIComponent(scanId)}/bulk-apply`,
  gstCatalogueBulkApplyDetail: (shopId: string, bulkApplyId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-catalogue-preparation/bulk-applies/${encodeURIComponent(bulkApplyId)}`,
  tallySettings: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/tally-settings`,
  tallyProfile: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/tally-profile`,
  tallyLedgerMappings: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/tally-profile/ledger-mappings`,
  gstFilingProfile: (shopId: string) =>
    `${API_BASE_URL}/shops/${encodeURIComponent(shopId)}/gst-filing-profile`,
  // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Keep the shared callback signature for existing callers.
  addBankAccount: (_: string) => `${API_BASE_URL}/bank-accounts`,
} as const;

export const MEMBERSHIP_ENDPOINTS = {
  // Shop-scoped membership administration. Role and status only: the account behind a membership
  // belongs to its holder.
  update: (shopId: string, userId: string) => `${API_BASE_URL}/shops/${shopId}/members/${userId}`,
  invitations: (shopId: string) => `${API_BASE_URL}/shops/${shopId}/invitations`,
  invitation: (shopId: string, invitationId: string) =>
    `${API_BASE_URL}/shops/${shopId}/invitations/${invitationId}`,
  acceptInvitation: (invitationId: string) => `${API_BASE_URL}/invitations/${invitationId}/accept`,
  invitationOnboardingContext: (invitationId: string) =>
    `${API_BASE_URL}/invitations/${invitationId}/onboarding/context`,
  completeInvitationOnboarding: (invitationId: string) =>
    `${API_BASE_URL}/invitations/${invitationId}/onboarding/complete`,
} as const;

export const SESSION_ENDPOINTS = {
  list: `${API_BASE_URL}/users/me/sessions`,
  revoke: (sessionId: string) => `${API_BASE_URL}/users/me/sessions/${sessionId}`,
  revokeAll: `${API_BASE_URL}/users/me/sessions/revoke-all`,
} as const;

export const USER_ENDPOINTS = {
  list: `${API_BASE_URL}/users`,
  me: `${API_BASE_URL}/users/me`,
  changePassword: `${API_BASE_URL}/users/me/change-password`,
} as const;

export const FINANCIAL_OPERATION_ENDPOINTS = {
  lookup: (operationType: string, operationKey: string) =>
    `${API_BASE_URL}/financial-operations/${operationType}/${encodeURIComponent(operationKey)}`,
} as const;

export const SUPPLIER_ENDPOINTS = {
  directory: `${API_BASE_URL}/suppliers/directory`,
  list: `${API_BASE_URL}/suppliers`,
  add: `${API_BASE_URL}/suppliers`,
  update: (supplierId: string) => `${API_BASE_URL}/suppliers/${supplierId}`,
  payments: (supplierId: string) => `${API_BASE_URL}/suppliers/${supplierId}/payments`,
} as const;

export const ITEM_ENDPOINTS = {
  list: `${API_BASE_URL}/items`,
  add: `${API_BASE_URL}/items`,
  stream: `${API_BASE_URL}/items/stream`,
  update: (itemId: string) => `${API_BASE_URL}/items/${itemId}`,
} as const;

export const INVENTORY_ENDPOINTS = {
  inbound: `${API_BASE_URL}/inventory/inbound`,
  inboundBatch: `${API_BASE_URL}/inventory/inbound/batch`,
  availableBatches: (searchTerm: string) =>
    `${API_BASE_URL}/inventory/batches/available?searchTerm=${encodeURIComponent(searchTerm)}`,
} as const;

export const ITEM_BARCODE_ENDPOINTS = {
  generate: `${API_BASE_URL}/items/barcodes/generate`,
  printLabels: `${API_BASE_URL}/items/barcodes/labels`,
} as const;

export const CREDIT_NOTE_ENDPOINTS = {
  list: `${API_BASE_URL}/credit-notes`,
  detail: (code: string) => `${API_BASE_URL}/credit-notes/${encodeURIComponent(code)}`,
  void: (code: string) => `${API_BASE_URL}/credit-notes/${encodeURIComponent(code)}/void`,
} as const;

export const SALE_ENDPOINTS = {
  list: `${API_BASE_URL}/sales`,
  record: `${API_BASE_URL}/sales`,
  preview: `${API_BASE_URL}/sales/preview`,
  detail: (saleId: string) => `${API_BASE_URL}/sales/${saleId}`,
  cancellationPreview: (saleId: string) =>
    `${API_BASE_URL}/sales/${encodeURIComponent(saleId)}/cancellation-preview`,
  cancellations: (saleId: string) =>
    `${API_BASE_URL}/sales/${encodeURIComponent(saleId)}/cancellations`,
  byIdempotencyKey: (idempotencyKey: string) =>
    `${API_BASE_URL}/sales/by-idempotency-key/${encodeURIComponent(idempotencyKey)}`,
  profitLoss: `${API_BASE_URL}/sales/profit-loss`,
  reserveInvoiceLease: `${API_BASE_URL}/sales/invoice-leases/reserve`,
  offlineSnapshotStream: `${API_BASE_URL}/sales/offline-snapshot/stream`,
  offlineSync: `${API_BASE_URL}/sales/offline-sync`,
  sellables: (searchTerm: string) =>
    `${API_BASE_URL}/sales/sellables?searchTerm=${encodeURIComponent(searchTerm)}`,
  creditNoteByCode: (code: string) => CREDIT_NOTE_ENDPOINTS.detail(code),
  creditNotePrintByCode: (code: string) =>
    `${API_BASE_URL}/credit-notes/${encodeURIComponent(code)}/print`,
} as const;

export const OFFLINE_RECONCILIATION_ENDPOINTS = {
  list: `${API_BASE_URL}/offline-reconciliation`,
  detail: (caseId: string) =>
    `${API_BASE_URL}/offline-reconciliation/${encodeURIComponent(caseId)}`,
  resolve: (caseId: string) =>
    `${API_BASE_URL}/offline-reconciliation/${encodeURIComponent(caseId)}/resolve`,
  recoverySubmissions: `${API_BASE_URL}/offline-reconciliation/recovery-submissions`,
} as const;

export const BANK_ACCOUNT_ENDPOINTS = {
  list: `${API_BASE_URL}/bank-accounts`,
  add: `${API_BASE_URL}/bank-accounts`,
  update: (id: string) => `${API_BASE_URL}/bank-accounts/${id}`,
  delete: (id: string) => `${API_BASE_URL}/bank-accounts/${id}`,
} as const;

export const EXPENSE_ENDPOINTS = {
  list: `${API_BASE_URL}/expenses`,
  record: `${API_BASE_URL}/expenses`,
  detail: (expenseId: string) => `${API_BASE_URL}/expenses/${expenseId}`,
  correct: (expenseId: string) => `${API_BASE_URL}/expenses/${expenseId}/correct`,
  categories: `${API_BASE_URL}/expenses/categories`,
} as const;

export const DISCOUNT_ENDPOINTS = {
  list: `${API_BASE_URL}/discounts`,
  create: `${API_BASE_URL}/discounts`,
  detail: (id: string) => `${API_BASE_URL}/discounts/${id}`,
  disable: (id: string) => `${API_BASE_URL}/discounts/${id}/disable`,
  preview: `${API_BASE_URL}/discounts/preview`,
} as const;

export const SERVICE_ENDPOINTS = {
  list: `${API_BASE_URL}/services`,
  add: `${API_BASE_URL}/services`,
  update: (serviceId: string) => `${API_BASE_URL}/services/${serviceId}`,
  activate: (serviceId: string) => `${API_BASE_URL}/services/${serviceId}/activate`,
  deactivate: (serviceId: string) => `${API_BASE_URL}/services/${serviceId}/deactivate`,
} as const;

export const EXPORT_ENDPOINTS = {
  jobs: `${API_BASE_URL}/exports/jobs`,
  job: (id: string) => `${API_BASE_URL}/exports/jobs/${encodeURIComponent(id)}`,
  jobFile: (id: string) => `${API_BASE_URL}/exports/jobs/${encodeURIComponent(id)}/file`,
  sales: `${API_BASE_URL}/exports/sales`,
  profitLoss: `${API_BASE_URL}/exports/profit-loss`,
  tally: `${API_BASE_URL}/exports/tally`,
  tallyBatches: `${API_BASE_URL}/exports/tally/batches`,
  tallyBatchFile: (id: string) => `${API_BASE_URL}/exports/tally/batches/${encodeURIComponent(id)}/file`,
  tallyOpeningBalances: `${API_BASE_URL}/exports/tally/opening-balances`,
} as const;

export const AUDIT_ENDPOINTS = {
  events: `${API_BASE_URL}/audit/events`,
} as const;

export const CONNECTIVITY_ENDPOINTS = {
  ping: `${API_BASE_URL}/ping`,
} as const;

export const PURCHASE_ORDER_ENDPOINTS = {
  list: `${API_BASE_URL}/purchase-orders`,
  create: `${API_BASE_URL}/purchase-orders`,
  detail: (id: string) => `${API_BASE_URL}/purchase-orders/${id}`,
  place: (id: string) => `${API_BASE_URL}/purchase-orders/${id}/place`,
  delete: (id: string) => `${API_BASE_URL}/purchase-orders/${id}`,
  cancel: (id: string) => `${API_BASE_URL}/purchase-orders/${id}/cancel`,
  close: (id: string) => `${API_BASE_URL}/purchase-orders/${id}/close`,
  receipts: (id: string) => `${API_BASE_URL}/purchase-orders/${id}/receipts`,
} as const;

export const DASHBOARD_ENDPOINTS = {
  overview: `${API_BASE_URL}/dashboard`,
} as const;

export const SUPPLIER_RETURN_ENDPOINTS = {
  page: `${API_BASE_URL}/supplier-returns/page`,
  list: `${API_BASE_URL}/supplier-returns`,
  preview: `${API_BASE_URL}/supplier-returns/preview`,
  detail: (id: string) => `${API_BASE_URL}/supplier-returns/${id}`,
  credit: (id: string) => `${API_BASE_URL}/supplier-returns/${id}/credit`,
  receipt: (id: string) => `${API_BASE_URL}/purchase-receipts/${id}`,
  reversal: (id: string) => `${API_BASE_URL}/purchase-receipts/${id}/reversal`,
  groupReversal: (id: string) => `${API_BASE_URL}/purchase-order-receipts/${id}/reversal`,
} as const;

export const GST_RETURN_ENDPOINTS = {
  periods: `${API_BASE_URL}/gst-returns/periods`,
  detail: (returnType: string, period: string) =>
    `${API_BASE_URL}/gst-returns/${encodeURIComponent(returnType)}/${encodeURIComponent(period)}`,
  prepare: (returnType: string, period: string) =>
    `${API_BASE_URL}/gst-returns/${encodeURIComponent(returnType)}/${encodeURIComponent(period)}/prepare`,
  file: (returnType: string, period: string) =>
    `${API_BASE_URL}/gst-returns/${encodeURIComponent(returnType)}/${encodeURIComponent(period)}/file`,
  gstr1Summary: (returnType: string, period: string) =>
    `${API_BASE_URL}/gst-returns/${encodeURIComponent(returnType)}/${encodeURIComponent(period)}/gstr1`,
  gstr1Export: (returnType: string, period: string) =>
    `${API_BASE_URL}/gst-returns/${encodeURIComponent(returnType)}/${encodeURIComponent(period)}/gstr1/export`,
  outwardLedgerGaps: `${API_BASE_URL}/gst/outward-ledger/gaps`,
  outwardLedgerBackfill: `${API_BASE_URL}/gst/outward-ledger/backfill`,
} as const;
