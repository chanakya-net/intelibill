using Intelibill.Domain.Entities;

namespace Intelibill.Application.Common.Audit;

public sealed class DomainEventAndExcludedAuditManifestProvider : IAuditManifestProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditManifestBuilder builder)
    {
        ConfigureExplicitAndDomainEventRoots(builder);
        ConfigureNotAuditedChildAndLedgerEntities(builder);
        ConfigureNotAuditedOperationalAndIdentityEntities(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureExplicitAndDomainEventRoots(AuditManifestBuilder builder)
    {
        builder.ExplicitOrDomainEvent<ExportJob>("ExportJob", "Audited via ExportJob.Requested staging and AuditedReadFilter.");
        builder.ExplicitOrDomainEvent<ShopMembership>("ShopMembership", "Audited via member domain events (slice 2d).");
        builder.ExplicitOrDomainEvent<ShopInvitation>("ShopInvitation", "Audited via invitation domain events (slice 2d).");
        builder.ExplicitOrDomainEvent<Sale>("Sale", "Audited via sale domain events (slice 2b).");
        builder.ExplicitOrDomainEvent<SaleReturn>("SaleReturn", "Audited via sale return domain events (slice 2b).");
        builder.ExplicitOrDomainEvent<CreditNote>("CreditNote", "Audited via credit note domain events (slice 2b).");
        builder.ExplicitOrDomainEvent<PaymentReceipt>("PaymentReceipt", "Audited via payment receipt domain events (slice 2b).");
        builder.ExplicitOrDomainEvent<PaymentAllocation>(
            "PaymentAllocation",
            "Audited via payment allocation domain events (slice 2b).");
        builder.ExplicitOrDomainEvent<OfflineSubmission>("OfflineSubmission", "Audited via offline submission domain events (slice 2b).");
        builder.ExplicitOrDomainEvent<ReconciliationIssue>(
            "ReconciliationIssue",
            "Audited via reconciliation domain events (slice 2b/2c).");
        builder.ExplicitOrDomainEvent<SupplierBill>("SupplierBill", "Audited via supplier bill domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<SupplierReturn>("SupplierReturn", "Audited via supplier return domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<Expense>("Expense", "Audited via expense domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<PurchaseOrder>("PurchaseOrder", "Audited via purchase order domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<InventoryAdjustment>(
            "InventoryAdjustment",
            "Audited via inventory adjustment domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<BatchDispositionChange>(
            "BatchDispositionChange",
            "Audited via batch disposition domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<TillSession>("TillSession", "Audited via till session domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<PostingPeriod>("PostingPeriod", "Audited via posting period domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<GstReturnPeriod>("GstReturnPeriod", "Audited via GST return period domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<Gstr3bAdjustment>("Gstr3bAdjustment", "Audited via GSTR-3B adjustment domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<Gstr2bImport>("Gstr2bImport", "Audited via GSTR-2B import domain events (slice 2c).");
        builder.ExplicitOrDomainEvent<ShopLicenseState>("ShopLicenseState", "Audited via licensing callback events (slice 5).");
    }

    private static void ConfigureNotAuditedChildAndLedgerEntities(AuditManifestBuilder builder)
    {
        builder.NotAudited<SaleItem>("Immutable sale line child row; root Sale is audited.");
        builder.NotAudited<SaleCancellation>("Immutable cancellation detail row; root Sale.Cancelled is audited.");
        builder.NotAudited<SaleCancellationLine>("Immutable cancellation line child row; root Sale.Cancelled is audited.");
        builder.NotAudited<SaleReturnItem>("Immutable sale return line child row; root SaleReturn is audited.");
        builder.NotAudited<SaleReturnSettlement>("Immutable sale return settlement child row; root SaleReturn is audited.");
        builder.NotAudited<CreditNoteRedemption>("Immutable credit note redemption child row; root CreditNote is audited.");
        builder.NotAudited<PaymentReversal>("Immutable payment reversal detail row; root PaymentReceipt.Reversed is audited.");
        builder.NotAudited<CustomerLedgerEntry>("Derived immutable accounting ledger entry; source document is audited.");
        builder.NotAudited<SupplierLedgerEntry>("Derived immutable accounting ledger entry; source document is audited.");
        builder.NotAudited<Inventory>("Derived stock balance updated by posted stock facts.");
        builder.NotAudited<InventoryBatch>("Stock batch balance and intake details; audited through purchasing and stock facts.");
        builder.NotAudited<StockTransaction>("Immutable stock movement ledger row; source operation is audited.");
        builder.NotAudited<StockCount>("Physical stock count record; stock impact audited via adjustment/count facts.");
        builder.NotAudited<BatchExpiryRevision>("Immutable expiry revision evidence row.");
        builder.NotAudited<BatchPriceRevision>("Immutable batch price revision evidence row.");
        builder.NotAudited<PurchaseOrderLine>("Child line row; root PurchaseOrder is audited.");
        builder.NotAudited<PurchaseOrderReceipt>("Receipt document row; audited via purchasing workflow.");
        builder.NotAudited<PurchaseOrderReceiptLine>("Child line row of PurchaseOrderReceipt.");
        builder.NotAudited<PurchaseReceiptValue>("Internal purchase receipt valuation projection.");
        builder.NotAudited<PurchaseReceiptCostAdjustment>("Immutable receipt cost adjustment ledger row.");
        builder.NotAudited<PurchaseReceiptReversal>("Immutable receipt reversal row; root SupplierReturn is audited.");
        builder.NotAudited<SupplierBillLine>("Immutable child line row; root SupplierBill is audited.");
        builder.NotAudited<SupplierReturnLine>("Immutable child line row; root SupplierReturn is audited.");
        builder.NotAudited<SupplierReturnCredit>("Immutable credit detail row; root SupplierReturn is audited.");
        builder.NotAudited<SupplierReturnCreditLine>("Immutable child line row of SupplierReturnCredit.");
        builder.NotAudited<ExpenseGstDetail>("Child GST detail row; root Expense is audited.");
        builder.NotAudited<GstInwardLine>("Immutable GST inward ledger projection; source bill or expense is audited.");
        builder.NotAudited<GstOutwardLine>("Immutable GST outward ledger projection; source sale or return is audited.");
        builder.NotAudited<GstReturnPeriodEvent>("Immutable internal audit log for GstReturnPeriod transitions.");
        builder.NotAudited<PostingPeriodEvent>("Immutable internal audit log for PostingPeriod transitions.");
        builder.NotAudited<Gstr2bLine>("Immutable parsed statement line; root Gstr2bImport is audited.");
        builder.NotAudited<Gstr2bMatch>("Derived matching result row for Gstr2bImport.");
        builder.NotAudited<Gstr2bMatchCase>("Reconciliation match case row; GSTR-2B workflow audited at import/case actions.");
        builder.NotAudited<Gstr2bMatchCaseEvent>("Immutable internal event log for Gstr2bMatchCase.");
        builder.NotAudited<ReconciliationCaseEvent>("Immutable internal event log for ReconciliationIssue.");
        builder.NotAudited<ShopTillSettingEvent>("Immutable event log for ShopTillSetting changes.");
        builder.NotAudited<TillSourceRecord>("Immutable till source ledger row; source business fact is audited.");
        builder.NotAudited<TillMovement>("Immutable till cash movement ledger row.");
        builder.NotAudited<TillClose>("Immutable till close snapshot; root TillSession.Closed is audited.");
        builder.NotAudited<TillCloseReview>("Immutable till close review record.");
        builder.NotAudited<TillLatePosting>("Immutable late posting marker row.");
        builder.NotAudited<TallyExportBatch>("Export batch artifact metadata; downloads are audited by AuditedReadFilter.");
        builder.NotAudited<TallyExportItem>("Canonical item hash cache for tracked Tally exports.");
        builder.NotAudited<TallyPartyLedger>("Immutable exported party ledger name mapping cache.");
        builder.NotAudited<OfflineExpiryEvidence>("Immutable offline expiry verification evidence row.");
        builder.NotAudited<LicenseHistoryReviewObservation>("Immutable offline licence history review evidence row.");
        builder.NotAudited<GstCatalogueScan>(
            "Operational GST catalogue scan cursor and progress; owner approvals are audited on Item and Service.");
        builder.NotAudited<GstCatalogueScanRow>(
            "Staged GST catalogue scan suggestion row; owner approvals are audited on Item and Service.");
        builder.NotAudited<GstCatalogueBulkApply>(
            "Idempotent bulk GST catalogue apply ledger; per-sellable approvals are audited on Item and Service.");
    }

    private static void ConfigureNotAuditedOperationalAndIdentityEntities(AuditManifestBuilder builder)
    {
        builder.NotAudited<InvoiceSequence>("Internal document numbering sequence counter.");
        builder.NotAudited<InvoiceLease>("Offline invoice number range lease record.");
        builder.NotAudited<ItemBarcodeSequence>("Internal barcode sequence counter.");
        builder.NotAudited<ServiceCodeSequence>("Internal service code sequence counter.");
        builder.NotAudited<PurchaseOrderSequence>("Internal purchase order numbering sequence counter.");
        builder.NotAudited<PurchaseOrderReceiptSequence>("Internal purchase receipt numbering sequence counter.");
        builder.NotAudited<OperationReceipt>("Idempotency operation receipt store.");
        builder.NotAudited<HsnCache>("External HSN lookup cache.");
        builder.NotAudited<RealtimeConnectionLease>("Ephemeral SignalR connection lease.");

        builder.NotAudited<User>("Account-scoped identity table with no shop; audited via identity outbox in slice 5.");
        builder.NotAudited<AuthSession>("Account-scoped session table with no shop; audited via identity outbox in slice 5.");
        builder.NotAudited<RefreshToken>("Credential token table; never audited in shop outbox.");
        builder.NotAudited<PasswordResetToken>("Credential reset token table; never audited in shop outbox.");
        builder.NotAudited<EmailOwnershipChallenge>("Ephemeral email verification challenge; never audited in shop outbox.");
        builder.NotAudited<PhoneChallenge>("Ephemeral phone OTP challenge; never audited in shop outbox.");
        builder.NotAudited<IdentityMail>("Outbound transactional email queue; no shop.");
        builder.NotAudited<IdentitySms>("Outbound transactional SMS queue; no shop.");
        builder.NotAudited<AccountLicenseRestriction>("Account-scoped licensing state; no shop.");
        builder.NotAudited<LicenseGrantEvidence>("Licensing cryptographic grant evidence; operational proof.");
        builder.NotAudited<OfflineLicenseGrant>("Offline licensing grant cache.");
        builder.NotAudited<OfflineLicensePermit>("Offline device licensing permit token.");
        builder.NotAudited<OfflineLicenseVerificationKey>("Public verification key cache for offline licensing.");
    }
}
