using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Intelibill.Shared.Web.Persistence;
using System.Reflection;
using Wolverine;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext(
    DbContextOptions<ApplicationDbContext> options,
    ICurrentSessionContext? currentSessionContext = null,
    IMessageBus? messageBus = null,
    AuditStagingBuffer? auditStagingBuffer = null) : DbContext(options)
{
    private readonly ICurrentSessionContext? _currentSessionContext = currentSessionContext;
    private readonly IMessageBus? _messageBus = messageBus;
    internal AuditStagingBuffer? AuditStagingBuffer => auditStagingBuffer;

    public DbSet<AuditOutboxEntry> AuditOutboxEntries => Set<AuditOutboxEntry>();
    public DbSet<IdentityAuditOutboxEntry> IdentityAuditOutboxEntries => Set<IdentityAuditOutboxEntry>();

    public DbSet<OfflineExpiryEvidence> OfflineExpiryEvidence => Set<OfflineExpiryEvidence>();
    public DbSet<BatchDispositionChange> BatchDispositionChanges => Set<BatchDispositionChange>();
    public DbSet<BatchExpiryRevision> BatchExpiryRevisions => Set<BatchExpiryRevision>();
    public DbSet<ShopExpiryState> ShopExpiryStates => Set<ShopExpiryState>();
    public DbSet<ExpiryPolicyRevision> ExpiryPolicyRevisions => Set<ExpiryPolicyRevision>();

    public DbSet<User> Users => Set<User>();
    public DbSet<Shop> Shops => Set<Shop>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<ShopMembership> ShopMemberships => Set<ShopMembership>();
    public DbSet<ShopInvitation> ShopInvitations => Set<ShopInvitation>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<PartyGstLookupSnapshot> PartyGstLookupSnapshots => Set<PartyGstLookupSnapshot>();
    public DbSet<CustomerLedgerEntry> CustomerLedgerEntries => Set<CustomerLedgerEntry>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Inventory> Inventory => Set<Inventory>();
    public DbSet<InventoryBatch> InventoryBatches => Set<InventoryBatch>();
    public DbSet<InventoryAdjustment> InventoryAdjustments => Set<InventoryAdjustment>();
    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();
    public DbSet<SupplierLedgerEntry> SupplierLedgerEntries => Set<SupplierLedgerEntry>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleCancellation> SaleCancellations => Set<SaleCancellation>();
    public DbSet<SaleCancellationLine> SaleCancellationLines => Set<SaleCancellationLine>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<ReconciliationIssue> ReconciliationIssues => Set<ReconciliationIssue>();
    public DbSet<LicenseHistoryReviewObservation> LicenseHistoryReviewObservations => Set<LicenseHistoryReviewObservation>();
    public DbSet<SaleReturn> SaleReturns => Set<SaleReturn>();
    public DbSet<SaleReturnItem> SaleReturnItems => Set<SaleReturnItem>();
    public DbSet<SaleReturnSettlement> SaleReturnSettlements => Set<SaleReturnSettlement>();
    public DbSet<InvoiceSequence> InvoiceSequences => Set<InvoiceSequence>();
    public DbSet<OfflineSubmission> OfflineSubmissions => Set<OfflineSubmission>();
    public DbSet<ReconciliationCaseEvent> ReconciliationCaseEvents => Set<ReconciliationCaseEvent>();
    public DbSet<InvoiceLease> InvoiceLeases => Set<InvoiceLease>();
    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<RealtimeConnectionLease> RealtimeConnectionLeases => Set<RealtimeConnectionLease>();
    public DbSet<ItemBarcodeSequence> ItemBarcodeSequences => Set<ItemBarcodeSequence>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<ServiceCodeSequence> ServiceCodeSequences => Set<ServiceCodeSequence>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<DiscountRule> DiscountRules => Set<DiscountRule>();
    public DbSet<HsnCache> HsnCaches => Set<HsnCache>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<PurchaseOrderSequence> PurchaseOrderSequences => Set<PurchaseOrderSequence>();
    public DbSet<PurchaseOrderReceipt> PurchaseOrderReceipts => Set<PurchaseOrderReceipt>();
    public DbSet<PurchaseOrderReceiptLine> PurchaseOrderReceiptLines => Set<PurchaseOrderReceiptLine>();
    public DbSet<PurchaseOrderReceiptSequence> PurchaseOrderReceiptSequences => Set<PurchaseOrderReceiptSequence>();
    public DbSet<CreditNote> CreditNotes => Set<CreditNote>();
    public DbSet<CreditNoteRedemption> CreditNoteRedemptions => Set<CreditNoteRedemption>();
    public DbSet<OperationReceipt> OperationReceipts => Set<OperationReceipt>();
    public DbSet<StockCount> StockCounts => Set<StockCount>();
    public DbSet<PurchaseReceiptValue> PurchaseReceiptValues => Set<PurchaseReceiptValue>();
    public DbSet<PurchaseReceiptCostAdjustment> PurchaseReceiptCostAdjustments => Set<PurchaseReceiptCostAdjustment>();
    public DbSet<BatchPriceRevision> BatchPriceRevisions => Set<BatchPriceRevision>();
    public DbSet<PaymentReceipt> PaymentReceipts => Set<PaymentReceipt>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<PaymentReversal> PaymentReversals => Set<PaymentReversal>();
    public DbSet<PostingPeriod> PostingPeriods => Set<PostingPeriod>();
    public DbSet<PostingPeriodEvent> PostingPeriodEvents => Set<PostingPeriodEvent>();

    public DbSet<SupplierReturn> SupplierReturns => Set<SupplierReturn>();
    public DbSet<SupplierReturnLine> SupplierReturnLines => Set<SupplierReturnLine>();
    public DbSet<SupplierReturnCredit> SupplierReturnCredits => Set<SupplierReturnCredit>();
    public DbSet<SupplierReturnCreditLine> SupplierReturnCreditLines => Set<SupplierReturnCreditLine>();
    public DbSet<PurchaseReceiptReversal> PurchaseReceiptReversals => Set<PurchaseReceiptReversal>();

    public DbSet<ShopTillSetting> ShopTillSettings => Set<ShopTillSetting>();
    public DbSet<ShopTillSettingEvent> ShopTillSettingEvents => Set<ShopTillSettingEvent>();
    public DbSet<ShopTallySettings> ShopTallySettings => Set<ShopTallySettings>();
    public DbSet<ExportJob> ExportJobs => Set<ExportJob>();
    public DbSet<GstCatalogueScan> GstCatalogueScans => Set<GstCatalogueScan>();
    public DbSet<GstCatalogueScanRow> GstCatalogueScanRows => Set<GstCatalogueScanRow>();
    public DbSet<GstCatalogueBulkApply> GstCatalogueBulkApplies => Set<GstCatalogueBulkApply>();
    public DbSet<ShopGstFilingProfileRevision> ShopGstFilingProfileRevisions => Set<ShopGstFilingProfileRevision>();
    public DbSet<SupplierBill> SupplierBills => Set<SupplierBill>();
    public DbSet<SupplierBillLine> SupplierBillLines => Set<SupplierBillLine>();
    public DbSet<ExpenseGstDetail> ExpenseGstDetails => Set<ExpenseGstDetail>();
    public DbSet<GstInwardLine> GstInwardLines => Set<GstInwardLine>();
    public DbSet<GstOutwardLine> GstOutwardLines => Set<GstOutwardLine>();
    public DbSet<GstReturnPeriod> GstReturnPeriods => Set<GstReturnPeriod>();
    public DbSet<GstReturnPeriodEvent> GstReturnPeriodEvents => Set<GstReturnPeriodEvent>();
    public DbSet<Gstr3bAdjustment> Gstr3bAdjustments => Set<Gstr3bAdjustment>();
    public DbSet<Gstr2bImport> Gstr2bImports => Set<Gstr2bImport>();
    public DbSet<Gstr2bLine> Gstr2bLines => Set<Gstr2bLine>();
    public DbSet<Gstr2bMatchCase> Gstr2bMatchCases => Set<Gstr2bMatchCase>();
    public DbSet<Gstr2bMatchCaseEvent> Gstr2bMatchCaseEvents => Set<Gstr2bMatchCaseEvent>();
    public DbSet<Gstr2bMatch> Gstr2bMatches => Set<Gstr2bMatch>();
    public DbSet<Till> Tills => Set<Till>();
    public DbSet<TillSession> TillSessions => Set<TillSession>();
    public DbSet<TillSourceRecord> TillSourceRecords => Set<TillSourceRecord>();
    public DbSet<TillMovement> TillMovements => Set<TillMovement>();
    public DbSet<TillClose> TillCloses => Set<TillClose>();
    public DbSet<TillCloseReview> TillCloseReviews => Set<TillCloseReview>();
    public DbSet<TillLatePosting> TillLatePostings => Set<TillLatePosting>();

#pragma warning disable CA1062 // An explicit null guard on optionsBuilder would change exception behavior.
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        var interceptors = optionsBuilder.Options.FindExtension<CoreOptionsExtension>()?.Interceptors;
        if (interceptors?.OfType<RowLockCommandInterceptor>().Any() != true)
        {
            optionsBuilder.AddInterceptors(RowLockCommandInterceptor.Instance);
        }
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on modelBuilder would change exception behavior.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ConfigurePostgresJsonFunctions();
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        if (Database.IsNpgsql())
        {
            // PostgreSQL's xmin changes on every write of the row, so every update of either row is
            // checked against the version it was read at, and a stale write is refused.
            modelBuilder.Entity<Inventory>()
                .Property(i => i.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<InventoryBatch>()
                .Property(b => b.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<SupplierBill>()
                .Property(b => b.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<PurchaseReceiptValue>()
                .Property(r => r.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<TillSession>()
                .Property(s => s.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<Sale>()
                .Property(s => s.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<SupplierReturn>()
                .Property(r => r.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<PostingPeriod>()
                .Property(p => p.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<GstReturnPeriod>()
                .Property(p => p.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<Gstr2bMatchCase>()
                .Property(item => item.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<ReconciliationIssue>()
                .Property(i => i.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<ExportJob>()
                .Property(j => j.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<Item>()
                .Property(i => i.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<Service>()
                .Property(s => s.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
            modelBuilder.Entity<GstCatalogueScan>()
                .Property(s => s.Version).IsRowVersion()
                .HasColumnName("xmin")
                .HasColumnType("xid");
        }

        base.OnModelCreating(modelBuilder);
    }
#pragma warning restore CA1062

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveAndPublishAsync(commitTransaction: false, cancellationToken);

    internal Task<int> SaveChangesAndCommitAsync(CancellationToken cancellationToken) =>
        SaveAndPublishAsync(commitTransaction: true, cancellationToken);

    private async Task<int> SaveAndPublishAsync(bool commitTransaction, CancellationToken cancellationToken)
    {
        var autoDetect = ChangeTracker.AutoDetectChangesEnabled;
        List<IDomainEvent> domainEvents;
        int result;
        try
        {
            if (autoDetect)
            {
                ChangeTracker.DetectChanges();
                // Until detection is restored, writes must use EF entries or explicit Add/Remove.
                // Plain property assignments here or in a save interceptor would be missed.
                ChangeTracker.AutoDetectChangesEnabled = false;
            }

            UpdateAuditFields();
            KeepBusinessHistory();

            // These events are published only after DB commit succeeds.
            // Use them for secondary work like sending receipts, welcome emails, or notifications.
            // Do not use them for core invariants that must commit atomically with primary write.
            domainEvents = ChangeTracker
                .Entries<BaseEntity>()
                .SelectMany(e => e.Entity.DomainEvents)
                .ToList();

            auditStagingBuffer?.SetDomainEvents(domainEvents);

            try
            {
                result = await base.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                DetachAddedAuditOutboxEntries();
                auditStagingBuffer?.Clear();
                throw;
            }

            foreach (var entry in ChangeTracker.Entries<BaseEntity>())
            {
                entry.Entity.ClearDomainEvents();
            }
        }
        finally
        {
            ChangeTracker.AutoDetectChangesEnabled = autoDetect;
        }

        if (commitTransaction)
        {
            await Database.CommitTransactionAsync(cancellationToken);
        }

        if (_messageBus is not null)
        {
            foreach (var domainEvent in domainEvents)
            {
                if (domainEvent is IAuditOnlyDomainEvent)
                {
                    continue;
                }

                await _messageBus.PublishAsync(domainEvent);
            }
        }

        return result;
    }

    private void DetachAddedAuditOutboxEntries()
    {
        foreach (var entry in ChangeTracker.Entries<AuditOutboxEntry>().ToArray())
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
        }

        foreach (var entry in ChangeTracker.Entries<IdentityAuditOutboxEntry>().ToArray())
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
        }
    }

    /// <summary>
    /// <see cref="User.RequiresOperatorRecovery"/> only ever becomes true. A whole-entity <c>Update</c> of a user
    /// read before another request committed a membership carries the stale false; it is not written, so the
    /// marker that request recorded survives.
    /// </summary>
    private void KeepBusinessHistory()
    {
        foreach (var entry in ChangeTracker.Entries<User>())
        {
            var marker = entry.Property(u => u.RequiresOperatorRecovery);
            if (entry.State == EntityState.Modified && !marker.CurrentValue)
            {
                marker.IsModified = false;
            }
        }
    }

    private void UpdateAuditFields()
    {
        var currentUserId = _currentSessionContext?.UserId;
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added && entry.Metadata.FindProperty("CreatedBy") is not null)
            {
                if (currentUserId.HasValue)
                {
                    entry.Property("CreatedBy").CurrentValue = currentUserId.Value;
                }
            }

            if (entry.State == EntityState.Modified)
            {
                entry.Property(nameof(BaseEntity.UpdatedAt)).CurrentValue = now;

                if (entry.Metadata.FindProperty("UpdatedBy") is not null)
                {
                    if (currentUserId.HasValue)
                    {
                        entry.Property("UpdatedBy").CurrentValue = currentUserId.Value;
                    }
                }
            }
        }
    }
}
