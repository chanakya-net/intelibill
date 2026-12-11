using Intelibill.Application.Features.SupplierLedger.Commands.MakeSupplierPayment;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Auth.Services;
using Intelibill.Application.Features.CreditNotes.Services;
using Intelibill.Application.Features.Discounts.Services;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Sales.Queries.GetProfitLossReport;
using Intelibill.Application.Features.Inventory.Services;
using Intelibill.Application.Features.Items.Services;
using Intelibill.Application.Features.OfflineReconciliation;
using Intelibill.Application.Features.OfflineSalesSnapshot.Services;
using Intelibill.Application.Features.Payments.Services;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Application.Features.Sales.Services.Returns;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
namespace Intelibill.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        RegisterPostingAndIntake(services);
        RegisterSessionAndShopServices(services);
        RegisterGstReturnsAndTally(services);
        RegisterSetupAndReconciliation(services);
        RegisterPurchasingAndInventory(services);
        RegisterSalesAndPayments(services);
        RegisterOfflineSales(services);
        RegisterAudit(services);
        return services;
    }

    private static void RegisterPostingAndIntake(IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);
        // Registered here rather than in Infrastructure: the session protocol is Application's,
        // and only this assembly can see the internal implementation.
        services.AddScoped<Features.Expiry.BatchDispositionService>();
        services.AddScoped<Features.Expiry.ExpiryPolicyService>();
        services.AddScoped<Features.Expiry.BatchDisposalPoster>();
        services.AddScoped<Features.Sales.Services.Cancellations.SaleCancellationStockRestorer>();
        services.AddScoped<Features.Sales.Services.Cancellations.SaleCancellationRecorder>();
        services.AddScoped<Features.Expiry.SaleExpiryGuard>();
        services.AddScoped<Features.Sales.Commands.RecordSale.SaleReplayReader>();
        services.AddScoped<Features.Sales.Commands.RecordSale.SalePostingContextReader>();
        services.AddScoped<Features.Sales.Commands.RecordSale.SaleLinePricer>();
        services.AddScoped<Features.Sales.Commands.RecordSale.SaleCreditDecider>();
        services.AddScoped<Features.Sales.Commands.RecordSale.SaleCreditNoteRedeemer>();
        services.AddScoped<Features.Sales.Services.SaleStockOutPoster>();
        services.AddScoped<Features.Sales.Commands.RecordSale.SaleStockAndDuePoster>();
        services.AddScoped<IOfflineLicenceHistoryAuthority, OfflineLicenceHistoryAuthority>();
        services.AddScoped<Features.Expiry.IOfflineExpiryAuthority, Features.Expiry.OfflineExpiryAuthority>();
        services.AddScoped<Features.Sales.Commands.SyncOfflineSales.OfflineTillReconciliationEligibility>();
        services.AddScoped<Features.Expiry.BatchExpiryRevisionService>();
        services.AddScoped<Features.Inventory.Services.StockIntakeAccess>();
        services.AddScoped<Features.Inventory.Commands.AddInventory.ReceiptIntakeResolver>();
        services.AddScoped<Features.Inventory.Commands.AddInventory.ReceiptStockAndPayablePoster>();
        services.AddScoped<Features.Inventory.Services.StockCorrectionAccess>();
        services.AddScoped<Features.Inventory.Commands.CorrectStockCount.StockCountPoster>();
        services.AddScoped<Features.Inventory.Commands.CreateAdjustment.StockAdjustmentPoster>();
        services.AddScoped<Features.PurchaseOrders.Services.PurchaseOrderTrading>();
        services.AddScoped<Features.PurchaseOrders.Services.PurchaseOrderHistory>();
    }

    private static void RegisterSessionAndShopServices(IServiceCollection services)
    {
        services.AddScoped<IAuthSessionService, AuthSessionService>();
        services.AddScoped<SaleReturnStockPoster>();
        services.AddScoped<Intelibill.Application.Features.Sales.Commands.RecordSaleReturn.SaleReturnPreparation>();
        services.AddScoped<Intelibill.Application.Features.Sales.Commands.RecordSaleReturn.SaleReturnCreditIssuer>();
        services.AddScoped<Intelibill.Application.Features.Sales.Commands.RecordSaleReturn.SaleReturnCreditStaging>();
        services.AddScoped<Features.Tills.ITillPostingService, Features.Tills.Services.TillPostingService>();
        services.AddScoped<Features.Tills.Services.TillDtoBuilder>();
        services.AddScoped<Features.Shops.TillSettings.ShopTillSettingsService>();
        services.AddScoped<Features.Shops.Commands.CreateShop.NewShopDefaults>();
        services.AddScoped<Features.Shops.GstLookup.GstLookupPreparation>();
        services.AddScoped<Features.Parties.PartyCreation>();
        services.AddScoped<Features.Parties.PartyCounterpartCreation>();
    }

    private static void RegisterGstReturnsAndTally(IServiceCollection services)
    {
        services.AddScoped<Features.GstReturns.Periods.Services.GstReturnTransitionRunner>();
        services.AddOptions<Features.GstReturns.Gstr3b.Gstr3bOptions>()
            .BindConfiguration("GstReturns:Gstr3b")
            .Validate(options => options.DifferenceThreshold >= 0, "The GSTR-3B difference threshold must be nonnegative.")
            .ValidateOnStart();
        services.AddScoped<Features.Exports.Tally.TallyExportAccess>();
        services.AddScoped<Features.GstReturns.Gstr3b.Gstr3bWorksheetService>();
        services.AddScoped<Features.GstReturns.Gstr3b.Gstr3bWorksheetBuilder>();
        services.AddScoped<Common.Gst.IGstReturnFiguresSource, Features.GstReturns.Gstr3b.Gstr3bFiguresSource>();
        Features.GstReturns.Gstr3b.Gstr3bWriteRegistration.AddGstr3bWrites(services);
        services.AddScoped<Features.GstReturns.Gstr2b.Services.Gstr2bAccess>();
        services.AddScoped<Features.GstReturns.Gstr2b.Commands.Gstr2bWriteScope>();
        services.AddScoped<Features.GstReturns.Gstr2b.Commands.Gstr2bCaseActionVerifier>();
        services.AddScoped<Features.GstReturns.Gstr2b.Services.Gstr2bCaseSync>();
        services.AddScoped<Features.GstReturns.Gstr2b.Services.Gstr2bPeriodSynchronizer>();
        services.AddScoped<Features.GstReturns.Gstr2b.Queries.Gstr2bReadService>();
        services.AddOptions<Features.GstReturns.Gstr2b.Matching.Gstr2bMatchingOptions>()
            .BindConfiguration("GstReturns:Gstr2b")
            .Validate(options => options.AmountTolerance is >= 0m and <= 100m && options.DateToleranceDays is >= 0 and <= 31,
                "GSTR-2B matching tolerances are outside the supported range.")
            .ValidateOnStart();
        services.AddScoped<Features.GstReturns.Gstr1.Services.Gstr1ReportLoader>();
        services.AddScoped<Features.GstReturns.Gstr1.Services.IGstr1SummaryProvider,
            Features.GstReturns.Gstr1.Services.Gstr1SummaryProvider>();
        services.AddScoped<Common.Gst.IGstReturnFiguresSource>(sp =>
            new Features.GstReturns.Gstr1.Services.Gstr1FiguresSource(
                Domain.Enums.GstReturnType.Gstr1,
                sp.GetRequiredService<Features.GstReturns.Gstr1.Services.Gstr1ReportLoader>()));
        services.AddScoped<Common.Gst.IGstReturnFiguresSource>(sp =>
            new Features.GstReturns.Gstr1.Services.Gstr1FiguresSource(
                Domain.Enums.GstReturnType.Iff,
                sp.GetRequiredService<Features.GstReturns.Gstr1.Services.Gstr1ReportLoader>()));
    }

    private static void RegisterSetupAndReconciliation(IServiceCollection services)
    {
        services.AddScoped<Features.Shops.Setup.ShopSetupService>();
        services.AddScoped<Features.Shops.GstApproval.SingleSellableGstApprovalService>();
        services.AddScoped<Features.Shops.Setup.ShopSetupAccess>();
        services.AddScoped<Features.Shops.Setup.ShopSetupSampleBuilder>();
        services.AddScoped<Features.Tills.Services.TillLifecycleService>();
        services.AddScoped<Features.Tills.Services.TillSourceSettlementService>();
        services.AddScoped<Features.Expenses.ExpenseGstStager>();
        services.AddScoped<Features.Tills.Services.TillReadService>();
        services.AddScoped<Features.OfflineReconciliation.Commands.ResolveReconciliationCase.ReconciliationCaseAuthorizer>();
        services.AddScoped<Features.OfflineReconciliation.Commands.ResolveReconciliationCase.ReconciliationExpiryReviewVerifier>();
        services.AddScoped<Features.OfflineReconciliation.Commands.ResolveReconciliationCase.ReconciliationStockCorrectionLinker>();
        services.AddScoped<Features.OfflineReconciliation.Commands.ResolveReconciliationCase.ReconciliationSaleLinker>();

        services.AddScoped<Common.Licensing.DefinitionCreationTransaction>();
        services.AddScoped<IItemCatalogStreamingService, ItemCatalogStreamingService>();
        services.AddScoped<IOfflineSalesSnapshotStreamingService, OfflineSalesSnapshotStreamingService>();
    }

    private static void RegisterPurchasingAndInventory(IServiceCollection services)
    {
        services.AddScoped<Features.SupplierBills.Services.SupplierBillDraftLoader>();
        services.AddScoped<Features.SupplierBills.Services.SupplierBillPoster>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.SupplierReturnService>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.SupplierReturnHistoryReader>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.SupplierReturnAccess>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.PurchaseReceiptReversalPolicy>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.PurchaseReceiptReversalService>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.SupplierReturnCreditPoster>();
        services.AddScoped<Features.SupplierReturns.Services.SupplierReturnDebitNotes>();
        services.AddScoped<Features.SupplierReturns.Services.SupplierReturnCreditNotes>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.SupplierReturnShipper>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.PurchaseReceiptDetailReader>();
        services.AddScoped<Intelibill.Application.Features.SupplierReturns.Services.PurchaseReceiptLotReverser>();

        services.AddScoped<IItemResolver, ItemResolver>();
        services.AddScoped<ISupplierResolver, SupplierResolver>();
        services.AddScoped<IBatchFactory, BatchFactory>();
        services.AddScoped<IBatchRetailTermsReviser, BatchRetailTermsReviser>();
        services.AddScoped<IInventoryUpdater, InventoryUpdater>();
        services.AddScoped<IInboundInventoryLineProcessor, InboundInventoryLineProcessor>();
        services.AddScoped<IInventoryAdjustmentNumberGenerator, InventoryAdjustmentNumberGenerator>();
        services.AddScoped<Features.Inventory.Commands.VoidBatch.BatchVoidSourceReader>();
        services.AddScoped<Features.Inventory.Commands.VoidBatch.BatchVoidPoster>();
        services.AddScoped<Features.PurchaseReceipts.Commands.CorrectReceiptCost.ReceiptCostSourceReader>();
        services.AddScoped<Features.PurchaseReceipts.Commands.CorrectReceiptCost.ReceiptCostCorrectionWriter>();
        services.AddScoped<Features.Inventory.Commands.ReassignBatchSupplier.BatchSupplierLedgerReassigner>();
    }

    private static void RegisterSalesAndPayments(IServiceCollection services)
    {
        services.AddScoped<ISaleLineValidator, SaleLineValidator>();
        services.AddScoped<ICustomerResolver, CustomerResolver>();
        services.AddScoped<ISaleReturnNumberGenerator, SaleReturnNumberGenerator>();
        services.AddScoped<ISaleReturnCalculator, SaleReturnCalculator>();
        services.AddScoped<ISaleReturnValidator, SaleReturnValidator>();
        services.AddSingleton<IReturnAccountingPolicy, ProportionalLineTaxReturnAccountingPolicy>();
        services.AddSingleton<IAccountingVoucherValidator, AccountingVoucherValidator>();
        services.AddScoped<ReturnAdjustmentReader>();
        services.AddScoped<SaleCancellationAdjustmentReader>();
        services.AddScoped<ISaleReturnMutationCoordinator, SaleReturnMutationCoordinator>();
        services.AddScoped<ISalePricingCalculator, SalePricingCalculator>();

        services.AddScoped<ICreditNoteCodeGenerator, CreditNoteCodeGenerator>();

        services.AddScoped<IPaymentAllocationPlanner, PaymentAllocationPlanner>();
        services.AddScoped<IPaymentTransactionRunner, PaymentTransactionRunner>();
        services.AddScoped<PaymentReceiptDtoBuilder>();
        services.AddScoped<PaymentCompletionPolicy>();
        services.AddScoped<PaymentReceiptPoster>();
        services.AddScoped<SupplierPaymentExpensePoster>();
        services.AddScoped<SupplierPaymentSubjectReader>();
        services.AddScoped<Features.SupplierBills.Services.SupplierBillCostUpdater>();
        services.AddScoped<ReversalLedgerEntryPoster>();

        services.AddScoped<Features.Sales.Services.Cancellations.SaleCancellationPolicy>();
        services.AddScoped<Features.Sales.Services.Cancellations.SaleCancellationCompletionPolicy>();
        services.AddScoped<Features.Sales.Services.Cancellations.SaleCancellationService>();
        services.AddScoped<SaleDtoBuilder>();
        services.AddScoped<RecordSaleCommandHandler>();
        services.AddScoped<SyncOfflineSalesCommandHandler>();

        services.AddScoped<ISalesExportDatasetBuilder, SalesExportDatasetBuilder>();
        services.AddScoped<ProfitLossReportBuilder>();

        services.AddScoped<DiscountRuleValidationService>();
    }

    private static void RegisterOfflineSales(IServiceCollection services)
    {
        services.AddScoped<IOfflineSaleVarianceAnalyzer, OfflineSaleVarianceAnalyzer>();
        services.AddScoped<IOfflineSalePoster, OfflineSalePoster>();
        services.AddScoped<LicenseHistoryReviewAssessment>();
        services.AddScoped<ReconciliationCaseMapper>();
        services.AddScoped<OfflineSaleTillSettler>();
        services.AddScoped<OfflineSaleCustomerReviewer>();
        services.AddScoped<OfflineSaleIssuingContextReader>();
        services.AddScoped<OfflineSaleStockAndDuePoster>();
        services.AddScoped<OfflineSaleReceiptReader>();
        services.AddScoped<Features.OfflineReconciliation.Commands.SubmitRecoveryBundle.RecoveryOperatorAuthorizer>();
        services.AddScoped<Features.OfflineReconciliation.Commands.SubmitRecoveryBundle.RecoveryInvoiceReceiver>();
    }

    private static void RegisterAudit(IServiceCollection services)
    {
        services.AddScoped<Common.Audit.AuditStagingBuffer>();
        services.AddScoped<Common.Audit.IAuditRecorder>(sp => sp.GetRequiredService<Common.Audit.AuditStagingBuffer>());
        services.AddSingleton<Common.Audit.AuditEventWriter>();
    }
}
