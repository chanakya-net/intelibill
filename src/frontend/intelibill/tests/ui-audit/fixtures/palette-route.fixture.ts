import type { SupplierBillDetail } from '@intelibill/api';
import type { PaymentReceiptDetail } from '../../../src/app/features/customers/services/customer.service';
import type { ShopSetupSample, ShopSetupStatus } from '../../../src/app/features/shops/services/shop-setup.models';
import { CANCELLATION_SALE } from './sale-invoices.fixture';
import type { AffiliationList } from '../../../src/app/features/billing/affiliations/affiliation-api';
import type { OwnerConsent, SlotTerm } from '../../../src/app/features/billing/coverage/coverage-slot.service';
import type { Gstr1SummaryDto } from '../../../src/app/features/gst-returns/services/gst-returns.models';
import type { GstCreditNoteDocumentDto } from '../../../src/app/features/sales/services/sale.models';
import type {
  PurchaseReceiptDetail,
  SupplierReturnDetail,
} from '../../../src/app/features/supplier-returns/services/supplier-return.models';

const termId = '00000000-0000-4000-8000-000000000002';
const paidThrough = '2028-02-29T04:30:00Z';

/** Default route responses must populate the routed component as well as its surrounding shell. */
export function paletteRouteResponse(path: string): unknown {
  switch (path) {
    case '/api/billing/accounts': return { accounts: [], nextCursor: null };
    case '/api/billing/plans': return { items: [], nextCursor: null };
    case '/api/billing/invitations': return { invitations: [], nextCursor: null };
    case '/api/billing/ownership-transfers': return { transfers: [], nextCursor: null };
    case '/api/payments/receipt-001': return paymentReceipt;
    case '/api/supplier-bills/' + supplierBill.id: return supplierBill;
    case '/api/purchase-receipts/receipt-001': return purchaseReceipt;
    case '/api/supplier-returns/return-001': return supplierReturn;
    case '/api/sales/returns/return-001/credit-note': return creditNote;
  }

  if (/^\/api\/shops\/[^/]+\/invitations$/.test(path)) return [];
  const setup = /^\/api\/shops\/([^/]+)\/setup$/.exec(path);
  if (setup) return shopSetup(setup[1]);
  if (path.endsWith('/setup/sample')) {
    const receipt = CANCELLATION_SALE.document;
    if (!receipt) throw new Error('The shop sample requires a frozen invoice.');
    return {
      isSample: true, lineType: 'Goods', generatedAt: '2026-11-08T05:00:00Z',
      document: { ...receipt, version: 3, number: '' },
    } satisfies ShopSetupSample;
  }
  const gst = /^\/api\/gst-returns\/gstr1\/(\d{4}-\d{2})\/gstr1$/.exec(path);
  if (gst) return emptyGstr1(gst[1]);
  return coverageResponse(path);
}

function shopSetup(shopId: string): ShopSetupStatus {
  const completed = ['business', 'tax', 'catalog', 'bank', 'sample'] as const;
  return {
    shopId, contractVersion: 1, canTrade: true,
    steps: completed.map(id => ({ id, state: 'complete', reasons: [] })),
    blockingReasons: [],
    permissions: { canEditShop: true, canEditCatalog: true, canSavePreferences: true },
    preferences: { version: 1, showOnStartup: false, sampleReceiptAcknowledgedAt: '2026-11-08T05:00:00Z' },
  };
}

function coverageResponse(path: string) {
  const accountPath = /^\/api\/billing\/accounts\/([^/]+)\/(.+)$/.exec(path);
  if (!accountPath) return undefined;
  const [, accountId, action] = accountPath;
  if (action === 'affiliations') {
    return { accountId, accountName: 'Audit account', requests: [], terms: [] } satisfies AffiliationList;
  }
  if (action === 'subscriptions/' + termId + '/slot-assignments') {
    return { termId, capacity: 1, unusedSlots: 0, paidThrough, eligibleShops: [], assignments: [], hasMore: false } satisfies SlotTerm;
  }
  const consent = /^slot-assignments\/([^/]+)\/([^/]+)\/consent$/.exec(action);
  if (!consent) return undefined;
  return {
    status: 'AppliedLocally',
    assignment: {
      accountId, termId, shopId: consent[1], assignmentId: consent[2], shopName: 'Audit shop',
      state: 'Applied', reason: null, activation: 'Acknowledged', merchantReceipt: 'Applied', coverageEndsAt: paidThrough,
    },
  } satisfies OwnerConsent;
}

function emptyGstr1(period: string): Gstr1SummaryDto {
  const [year, month] = period.split('-');
  return {
    returnType: 'Gstr1', periodKind: 'Month', period, periodStart: period + '-01',
    periodEnd: new Date(Date.UTC(Number(year), Number(month), 0)).toISOString().slice(0, 10),
    fp: month + year, gstin: '29ABCDE1234F1Z5', filingFrequency: 'Monthly', status: 'Open',
    preparedAt: null, preparedHash: null, filedAt: null, filedOn: null, arn: null, figuresHash: 'd'.repeat(64),
    isDraft: true, carriedForwardCount: 0, unprojectedSalesCount: 0, checklist: [],
    totals: { taxableValue: 0, igst: 0, cgst: 0, sgstUtgst: 0, cess: 0, documentCount: 0 },
    sectionCounts: { b2b: 0, b2cl: 0, b2cs: 0, cdnr: 0, cdnur: 0, exemp: 0, hsnB2b: 0, hsnB2c: 0, docs: 0 },
    sections: { b2b: [], b2cl: [], b2cs: [], cdnr: [], cdnur: [], exemp: [], hsnB2b: [], hsnB2c: [], docs: [] },
  };
}

const purchaseReceipt: PurchaseReceiptDetail = {
  receiptValueId: 'receipt-001', inventoryBatchId: 'batch-001', itemId: 'item-001', supplierId: 'supplier-001',
  purchaseOrderReceiptLineId: null, batchNumber: 'Lot A', itemName: 'Rice', uqc: 'NOS', quantityScale: 0,
  receiptVersion: 1, batchVersion: 1, receivedQuantity: 10, availableQuantity: 10, returnedQuantity: 0, reversedQuantity: 0,
  netRetainedQuantity: 10, returnableQuantity: 10, effectiveTotalCost: 1000, returnCreditAmount: 0, allocatedPaymentAmount: 0,
  netPayableAmount: 1000, outstandingAmount: 1000, supplierCreditAmount: 0, suggestedCreditAmount: 1000, isVoided: false,
  reversalEligibilityReasons: [], returns: [], reversals: [],
};

const supplierReturn: SupplierReturnDetail = {
  returnId: 'return-001', supplierId: 'supplier-001', returnNumber: 'SR-001', status: 'PendingSupplierCredit',
  version: 1, reason: 'Damaged packaging', shippedAt: '2026-11-07T12:00:00Z', businessDate: '2026-11-07',
  businessTimeZoneId: 'Asia/Kolkata', shopName: 'Audit shop', supplierName: 'Supplier', credit: null,
  lines: [{
    returnLineId: 'line-001', receiptValueId: 'receipt-001', inventoryBatchId: 'batch-001', itemId: 'item-001',
    purchaseOrderReceiptLineId: null, quantity: 1, proposedCreditAmount: 100, receivedQuantity: 10, effectiveTotalCost: 1000,
    itemName: 'Rice', uqc: 'NOS', sourceReference: 'Supplier bill', stockTransactionId: 'movement-001', acceptedAmount: null,
    supplierLedgerEntryId: null,
  }],
};

const creditNote: GstCreditNoteDocumentDto = {
  saleReturnId: 'return-001', returnNumber: 'RET-001', status: 'Issued', voidedAt: null, voidReason: null,
  document: {
    version: 1, nature: 'CreditNote', issuedAt: '2026-11-05T08:00:00Z', businessDate: '2026-11-05', fiscalYearStart: 2026,
    seriesCode: 'CN', number: 'CN/2627/000012', placeOfSupplyStateCode: '27', placeOfSupplyStateName: 'Maharashtra',
    isInterstate: false, reverseCharge: false, reason: 'SalesReturn', taxCalculation: 'component-split/1',
    seller: {
      legalName: 'Audit Traders', tradeName: 'Audit shop', address: 'Pune', stateCode: '27', stateName: 'Maharashtra',
      gstin: '27AAPFU0939F1ZV', taxRegime: 'Regular',
    },
    buyer: { name: 'Retail customer', phone: null, address: null, gstin: null, stateCode: '27', stateName: 'Maharashtra' },
    original: { number: 'A/2627/000042', businessDate: '2026-11-03', documentType: 'TaxInvoice', fiscalYearStart: 2026, invoiceTotal: 236 },
    lines: [{
      lineNumber: 1, originalLineNumber: 1, saleItemId: 'sale-item-1', description: 'Rice', hsnOrSac: '10063020',
      uom: 'NOS', quantity: 1, taxableValue: 100, taxRatePercent: 18, supplyClass: 'Taxable', lineTotal: 118,
      taxComponents: [
        { kind: 'Cgst', ratePercent: 9, taxableBase: 100, amount: 9 },
        { kind: 'Sgst', ratePercent: 9, taxableBase: 100, amount: 9 },
      ],
    }],
    totals: {
      taxableValue: 100, exemptValue: 0, totalTax: 18, noteValue: 118,
      components: [
        { kind: 'Cgst', ratePercent: 9, taxableBase: 100, amount: 9 },
        { kind: 'Sgst', ratePercent: 9, taxableBase: 100, amount: 9 },
      ],
    },
  },
};

const paymentReceipt: PaymentReceiptDetail = {
  receiptId: 'receipt-001', partyType: 'Customer', partyId: 'customer-001', partyName: 'Retail customer',
  amount: 100, method: 'Cash', externalReference: null, businessDate: '2026-11-07', receivedAt: '2026-11-07T10:00:00Z',
  notes: null, createdByName: 'Owner Auditor', allocatedAmount: 0, unallocatedAmount: 100, allocations: [], reversal: null,
};

const supplierBill: SupplierBillDetail = {
  id: 'ab000000-0000-0000-0000-000000000001', supplierId: 'supplier-001', supplierLegalName: 'Supplier',
  documentType: 'Invoice', source: 'Standalone', supplierDocumentNumber: 'INV-001',
  supplierDocumentDate: '2026-11-07', bookingDate: '2026-11-07', returnPeriod: 202611,
  documentTotal: 105, payableAmount: 105, payableEffect: 'NotPosted', status: 'Recorded', reverseCharge: false,
  fiscalYearStart: '2026-04-01', originalBillId: null, originalDocumentNumber: null, originalDocumentDate: null,
  supplierGstin: '29ABCDE1234F1ZS', supplierStateCode: '29', supplierRegistrationType: 'Regular',
  recipientGstin: '29AAPFU0939F1ZV', recipientStateCode: '29', recipientTaxRegime: 'Regular', placeOfSupplyStateCode: '29',
  isInterstate: false, taxableTotal: 100, igstTotal: 0, cgstTotal: 2.5, sgstUtgstTotal: 2.5, cessTotal: 0, roundOff: 0,
  externalSelfInvoiceNumber: null, externalSelfInvoiceDate: null, notes: null, voidedAt: null, voidReason: null, totalMatchesEntered: true,
  lines: [{
    receiptValueId: null, itemId: null, serviceId: null, description: 'Rice', hsnSac: '1006', uqc: 'NOS', quantity: 1,
    supplyClass: 'Taxable', taxableValue: 100, ratePercent: 5, cessRatePercent: 0, itcEligibility: 'Eligible', itcNature: 'Inputs',
    id: 'line-001', lineNumber: 1, igst: 0, cgst: 2.5, sgstUtgst: 2.5, isUtgst: false, cess: 0, lineTotal: 105,
    itcIgst: 0, itcCgst: 2.5, itcSgstUtgst: 2.5, itcCess: 0,
  }],
};
