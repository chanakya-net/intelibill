using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class AuditSlice2cOperationsTests
#pragma warning restore CA1506
{
    [Fact]
    public async Task AccountingOperations_TillLifecycleAndPostingPeriods_CaptureFactsWithoutPersonalCashierName()
    {
        var harness = CreateSut();
        await using var context = harness.Context;

        var tillId = Guid.NewGuid();
        var cashierId = Guid.NewGuid();
        var session = TillSession.Open(
            ShopId,
            tillId,
            cashierId,
            "Counter 1",
            "Anita Cashier Personal",
            ActorId,
            FixedNow,
            FixedDate,
            "Asia/Kolkata",
            1000m,
            "Manager opened").Value;
        context.TillSessions.Add(session);
        await context.SaveChangesAsync();

        VerifyTillOperationAudits(context, session);
        await context.SaveChangesAsync();

        var totals = new TillTotals(
            new Dictionary<ReceiptTenderMethod, decimal> { [ReceiptTenderMethod.Cash] = 500m },
            new Dictionary<string, decimal> { ["cash-in"] = 200m, ["sale"] = 300m },
            0m,
            0m,
            0m,
            2);
        var close = session.Close(
            totals,
            1480m,
            ActorId,
            FixedNow.AddHours(2),
            FixedDate,
            "Short by twenty rupees",
            awaitingReview: true,
            finalizeOverdue: false,
            overrideReason: "Manager closed").Value;
        context.TillCloses.Add(close);
        await context.SaveChangesAsync();

        var review = TillCloseReview.Record(close, ActorId, FixedNow.AddHours(3), "Variance reviewed and accepted").Value;
        context.TillCloseReviews.Add(review);
        await context.SaveChangesAsync();

        var period = PostingPeriod.Open(ShopId, new DateOnly(2026, 11, 1));
        Assert.False(period.Close(ActorId, FixedNow, FixedDate, "Month-end books closed").IsError);
        Assert.False(period.Reopen(ActorId, FixedNow.AddMinutes(1), "Late adjustment required").IsError);
        context.PostingPeriods.Add(period);
        await context.SaveChangesAsync();

        var rows = await ReadOutboxAsync(context);
        Assert.All(rows, row => Assert.DoesNotContain("Anita Cashier Personal", row.Payload, StringComparison.Ordinal));

        var actions = rows.Select(ReadAction).ToList();
        Assert.Equal(
            [
                AuditActions.TillOpened,
                AuditActions.TillCashMovementRecorded,
                AuditActions.TillClosed,
                AuditActions.TillCloseReviewed,
                AuditActions.PostingPeriodClosed,
                AuditActions.PostingPeriodReopened,
            ],
            actions);

        using var closeDoc = JsonDocument.Parse(rows[2].Payload);
        Assert.Equal("-20", closeDoc.RootElement.GetProperty("summary").GetProperty("variance").GetString());
        Assert.Equal("true", closeDoc.RootElement.GetProperty("summary").GetProperty("awaitingReview").GetString());

        using var periodCloseDoc = JsonDocument.Parse(rows[4].Payload);
        Assert.Equal("Settings", periodCloseDoc.RootElement.GetProperty("category").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    private static void VerifyTillOperationAudits(ApplicationDbContext context, TillSession session)
    {
        var manualSource = TillSourceRecord.Record(
            session,
            TillMovementSource.ManualCash,
            Guid.NewGuid(),
            "cash-in",
            "op-manual-1",
            ActorId,
            FixedNow.AddMinutes(5),
            FixedNow.AddMinutes(5),
            "Change float added",
            "Manager override",
            new TillNonCashSettlement(0m, 0m, 0m)).Value;
        var manualMovement = TillMovement.Record(
            session,
            manualSource,
            1,
            new TenderLine(ReceiptTenderMethod.Cash, 200m, null, null, null, null),
            1m,
            ActorId,
            FixedNow.AddMinutes(5),
            null).Value;

        var saleSource = TillSourceRecord.Record(
            session,
            TillMovementSource.OnlineSale,
            Guid.NewGuid(),
            "sale",
            "op-sale-1",
            ActorId,
            FixedNow.AddMinutes(10),
            FixedNow.AddMinutes(10),
            null,
            "Manager override",
            new TillNonCashSettlement(0m, 0m, 0m)).Value;
        var saleMovement = TillMovement.Record(
            session,
            saleSource,
            1,
            new TenderLine(ReceiptTenderMethod.Cash, 300m, null, null, null, null),
            1m,
            ActorId,
            FixedNow.AddMinutes(10),
            null).Value;

        context.TillSourceRecords.AddRange(manualSource, saleSource);
        context.TillMovements.AddRange(manualMovement, saleMovement);
    }

    [Fact]
    public async Task GstOperations_ReturnsGstr3bAdjustmentsAndGstr2bCases_CaptureAuditFacts()
    {
        var harness = CreateSut();
        await using var context = harness.Context;

        const string gstin = "29AAPFU0939F1ZR";
        var returnPeriod = GstReturnPeriod.Open(ShopId, gstin, GstReturnType.Gstr3b, GstPeriodKind.Month, new DateOnly(2026, 11, 1));
        var figures = new GstReturnFigures("{}", SampleHash);
        Assert.False(returnPeriod.Prepare(figures, ActorId, FixedNow, FixedDate).IsError);
        Assert.False(returnPeriod.File(figures, SampleHash, "AA2912260001234", FixedDate, ActorId, FixedNow, FixedDate).IsError);
        _ = returnPeriod.RecordPostingReopenAcknowledged("Reopen after filing", ActorId, FixedNow.AddMinutes(5));
        context.GstReturnPeriods.Add(returnPeriod);

        var adjustment = Gstr3bAdjustment.Record(
            ShopId,
            returnPeriod.Id,
            Gstr3bRowCode.R4B1,
            Gstr3bAdjustmentBasis.Section175,
            new Gstr3bAmounts(0m, 100m, 0m, 0m, 0m),
            "Blocked ITC reversal",
            ActorId,
            FixedNow).Value;
        var reversal = adjustment.CreateReversal(ActorId, FixedNow.AddMinutes(2), "Reversed in error").Value;
        context.Gstr3bAdjustments.AddRange(adjustment, reversal);

        var periodKey = new Gstr2bPeriodKey(ShopId, gstin, new GstReturnMonth(202611));
        var gstr2bImport = Gstr2bImport.Create(
            periodKey,
            1,
            Gstr2bSourceFormat.Json,
            "1.0",
            FixedDate,
            SampleHash,
            "{}",
            12,
            new Gstr2bAmounts(10000m, 1800m, 0m, 0m, 0m),
            ActorId,
            FixedNow);
        gstr2bImport.MarkMatched(FixedNow.AddMinutes(1));
        gstr2bImport.RecordManualRematch(FixedNow.AddMinutes(2));
        context.Gstr2bImports.Add(gstr2bImport);

        var matchCase = Gstr2bMatchCase.Open(
            periodKey,
            "key-1",
            Gstr2bMatchOutcome.OnlyIn2B,
            Guid.NewGuid(),
            null,
            "27BBBBB0000B1Z5",
            ActorId,
            FixedNow);
        Assert.False(matchCase.FlagSupplier("Verify invoice with vendor", ActorId, FixedNow.AddMinutes(3)).IsError);
        Assert.False(matchCase.Defer(new GstReturnMonth(202612), "Goods received next month", ActorId, FixedNow.AddMinutes(4)).IsError);
        Assert.False(matchCase.Reopen(Gstr2bMatchOutcome.OnlyIn2B, FixedNow.AddMinutes(5)).IsError);
        context.Gstr2bMatchCases.Add(matchCase);
        await context.SaveChangesAsync();

        await VerifyGstOperationAuditsAsync(harness, context);
    }

    private static async Task VerifyGstOperationAuditsAsync(CaptureHarness harness, ApplicationDbContext context)
    {
        var rows = await ReadOutboxAsync(context);
        var actions = rows.Select(ReadAction).ToList();
        Assert.Equal(
            [
                AuditActions.GstReturnPrepared,
                AuditActions.GstReturnFiled,
                AuditActions.GstReturnPostingReopenAcknowledged,
                AuditActions.Gstr3bAdjustmentRecorded,
                AuditActions.Gstr3bAdjustmentReversed,
                AuditActions.Gstr2bStatementImported,
                AuditActions.Gstr2bStatementRematched,
                AuditActions.Gstr2bMatchCaseSupplierFlagged,
                AuditActions.Gstr2bMatchCaseResolved,
                AuditActions.Gstr2bMatchCaseReopened,
            ],
            actions);

        using var filedDoc = JsonDocument.Parse(rows[1].Payload);
        Assert.Equal("AA2912260001234", filedDoc.RootElement.GetProperty("summary").GetProperty("arn").GetString());

        using var resolvedDoc = JsonDocument.Parse(rows[8].Payload);
        Assert.Equal("Defer", resolvedDoc.RootElement.GetProperty("summary").GetProperty("resolution").GetString());
        Assert.Equal("202612", resolvedDoc.RootElement.GetProperty("summary").GetProperty("deferredToPeriod").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private static IReadOnlyList<IDomainEvent> CreateAllSampleDomainEvents() =>
#pragma warning restore CA1506
    [
        new SupplierBillBookedDomainEvent(
            ShopId, Guid.NewGuid(), Guid.NewGuid(), SupplierBillDocumentType.Invoice, SupplierBillSource.Standalone,
            "BILL-1", FixedDate, FixedDate, 202612, 1000m, 1180m, 1180m, 2, false),
        new SupplierBillVoidedDomainEvent(
            ShopId, Guid.NewGuid(), Guid.NewGuid(), SupplierBillDocumentType.Invoice, "BILL-1", 1180m, "Duplicate"),
        new SupplierReturnRecordedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "SR-1", FixedDate, "Damaged"),
        new SupplierReturnCreditAcceptedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "SR-1", Guid.NewGuid(), 150m, 1),
        new PurchaseReceiptReversedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "RR-1", 5m, 500m, FixedDate, "Wrong lot"),
        new PurchaseReceiptCostCorrectedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 100m, 120m, 20m, "Freight"),
        new PurchaseOrderCreatedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "PO-1", FixedDate, FixedDate.AddDays(2)),
        new PurchaseOrderUpdatedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "PO-1", 3, 900m),
        new PurchaseOrderDeletedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "PO-1"),
        new PurchaseOrderPlacedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "PO-1", 3, 900m),
        new PurchaseOrderReceivedDomainEvent(
            ShopId, Guid.NewGuid(), Guid.NewGuid(), "PO-1", Guid.NewGuid(), "POR-1", PurchaseOrderStatus.Received, 2, 10m, 500m),
        new PurchaseOrderCancelledDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "PO-1", "Cancelled"),
        new PurchaseOrderClosedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), "PO-1", "Closed short"),
        new ExpenseRecordedDomainEvent(ShopId, Guid.NewGuid(), CategoryId, 250m, FixedDate, ExpenseTreatment.Operating),
        new ExpenseCorrectedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), CategoryId, 300m, FixedDate, ExpenseTreatment.Operating),
        new InventoryAdjustmentRecordedDomainEvent(
            ShopId, Guid.NewGuid(), ItemId, Guid.NewGuid(), "ADJ-1", InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged, 2m, 50m, 100m, 10m, 8m),
        new InventoryAdjustmentVoidedDomainEvent(
            ShopId, Guid.NewGuid(), ItemId, Guid.NewGuid(), "ADJ-1", InventoryAdjustmentDirection.Decrease, 2m, "Error"),
        new StockCountRecordedDomainEvent(ShopId, Guid.NewGuid(), ItemId, Guid.NewGuid(), 10m, 9m, -1m, Guid.NewGuid(), "Count"),
        new BatchDispositionRecordedDomainEvent(
            ShopId, Guid.NewGuid(), ItemId, Guid.NewGuid(), Guid.NewGuid(), "Dispose", 2m, "SaleReturn", Guid.NewGuid(),
            "Expiry.Expired", FixedDate, Guid.NewGuid()),
        new BatchPriceRevisedDomainEvent(ShopId, ItemId, Guid.NewGuid(), "B-1", 100m, 110m, 90m, 95m, 12m, 18m, true, true),
        new BatchExpiryRevisedDomainEvent(ShopId, ItemId, Guid.NewGuid(), "B-1", FixedDate, FixedDate.AddDays(30), null, null, "Typo"),
        new InventoryBatchPricingChangedDomainEvent(ShopId, ItemId, Guid.NewGuid()),
        new InventoryBatchVoidedDomainEvent(ShopId, ItemId, Guid.NewGuid()),
        new InventoryBatchVoidedAuditDomainEvent(ShopId, ItemId, Guid.NewGuid(), "B-1", 10m),
        new InventoryBatchSupplierReassignedDomainEvent(ShopId, ItemId, Guid.NewGuid(), "B-1", Guid.NewGuid(), Guid.NewGuid()),
        new TillSessionOpenedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Counter 1", FixedDate, 500m, false),
        new TillCashMovementRecordedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), 1, "cash-in", 100m, "Float"),
        new TillSessionClosedDomainEvent(
            ShopId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Counter 1", FixedDate, 500m, 600m, 590m, -10m, false, true, "Short"),
        new TillCloseReviewedDomainEvent(ShopId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), -10m, "Reviewed"),
        new PostingPeriodClosedDomainEvent(ShopId, Guid.NewGuid(), new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "Closed"),
        new PostingPeriodReopenedDomainEvent(ShopId, Guid.NewGuid(), new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "Reopened"),
        new GstReturnPreparedDomainEvent(
            ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", GstReturnType.Gstr3b, GstPeriodKind.Month,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), SampleHash),
        new GstReturnFiledDomainEvent(
            ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", GstReturnType.Gstr3b, GstPeriodKind.Month,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "AA2912260001234", FixedDate, SampleHash),
        new GstReturnPostingReopenAcknowledgedDomainEvent(
            ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", GstReturnType.Gstr3b,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "AA2912260001234", "Reopen"),
        new Gstr3bAdjustmentRecordedDomainEvent(
            ShopId, Guid.NewGuid(), Guid.NewGuid(), Gstr3bRowCode.R4B1, Gstr3bAdjustmentBasis.Section175,
            null, 50m, 0m, 0m, 0m, "Manual", null),
        new Gstr3bAdjustmentReversedDomainEvent(
            ShopId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Gstr3bRowCode.R4B1,
            Gstr3bAdjustmentBasis.Section175, null, 50m, 0m, 0m, 0m, "Reversal"),
        new Gstr2bStatementImportedDomainEvent(
            ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", 202611, 1, Gstr2bSourceFormat.Json, 5, 1000m, 180m, 0m, 0m, 0m, SampleHash),
        new Gstr2bStatementRematchedDomainEvent(ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", 202611, 1, 5),
        new Gstr2bMatchCaseResolvedDomainEvent(
            ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", 202611, Gstr2bCaseAction.Defer,
            Gstr2bMatchOutcome.OnlyIn2B, null, null, 202612, "Deferred"),
        new Gstr2bMatchCaseSupplierFlaggedDomainEvent(
            ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", 202611, Gstr2bMatchOutcome.OnlyInBooks, "27BBBBB0000B1Z5", "Flagged"),
        new Gstr2bMatchCaseReopenedDomainEvent(
            ShopId, Guid.NewGuid(), "29ABCDE1234F1Z5", 202611, Gstr2bCaseAction.LinkToBill, Gstr2bMatchOutcome.OnlyIn2B),
    ];

    private static Supplier CreateRegularSupplier()
    {
        var gstProfile = SupplierGstProfile.Create(
            SupplierRegistrationType.Regular,
            "29AAPFU0939F1ZR",
            "29",
            null,
            "Ramesh Personal Contact").Value;
        return Supplier.Create(
            ShopId,
            "Ramesh Personal Contact",
            contactPersonName: "Ramesh Personal Contact",
            contactPersonPhone: "9876543210",
            new SupplierAddress("12 MG Road", "Bengaluru", "560001"),
            gstProfile,
            isActive: true,
            isPreferred: false);
    }

    private static IAuditContext CreateAuditContext()
    {
        var auditContext = Substitute.For<IAuditContext>();
        auditContext.ActiveShopId.Returns(ShopId);
        auditContext.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(call => call.ArgAt<AuditActor?>(0)
                ?? new AuditActor(AuditActorKind.User, ActorId, "Owner", null));
        return auditContext;
    }

    private static CaptureHarness CreateSut()
    {
        var services = new ServiceCollection();
        services.AddAuditCapture();
        using var provider = services.BuildServiceProvider();
        var manifest = provider.GetRequiredService<AuditManifest>();
        var actionMap = provider.GetRequiredService<AuditActionMap>();
        var classifier = provider.GetRequiredService<IAuditFieldClassifier>();

        var buffer = new AuditStagingBuffer();
        var interceptor = new AuditCaptureInterceptor(
            CreateAuditContext(),
            buffer,
            new AuditEventWriter(fieldClassifier: classifier),
            TimeProvider.System,
            manifest,
            actionMap);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-slice2c-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        var bus = Substitute.For<IMessageBus>();
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var context = new ApplicationDbContext(options, messageBus: bus, auditStagingBuffer: buffer);
#pragma warning restore CA2000
        return new CaptureHarness(context, bus);
    }

    private static async Task<List<Intelibill.Infrastructure.Data.Audit.AuditOutboxEntry>> ReadOutboxAsync(ApplicationDbContext context) =>
        await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();

    private static string? ReadAction(Intelibill.Infrastructure.Data.Audit.AuditOutboxEntry entry)
    {
        using var doc = JsonDocument.Parse(entry.Payload);
        return doc.RootElement.GetProperty("action").GetString();
    }

    private sealed record CaptureHarness(ApplicationDbContext Context, IMessageBus MessageBus);
}
