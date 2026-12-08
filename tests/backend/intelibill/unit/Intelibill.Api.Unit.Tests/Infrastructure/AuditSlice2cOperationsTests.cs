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

public sealed class AuditSlice2cOperationsTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ActorId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ItemId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid CategoryId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly FixedDate = new(2026, 12, 8);
    private static readonly string SampleHash = new('a', 64);

    [Fact]
    public void OperationsActionMapProviders_MapEverySlice2cEventWithZeroDroppedFields()
    {
        var services = new ServiceCollection();
        services.AddAuditCapture();
        using var provider = services.BuildServiceProvider();

        var actionMap = provider.GetRequiredService<AuditActionMap>();
        var classifier = provider.GetRequiredService<IAuditFieldClassifier>();
        var writer = new AuditEventWriter(fieldClassifier: classifier);
        var auditContext = CreateAuditContext();

        var sampleEvents = CreateAllSampleDomainEvents();
        foreach (var domainEvent in sampleEvents)
        {
            Assert.True(
                actionMap.IsMappedOrIgnored(domainEvent.GetType()),
                $"Domain event {domainEvent.GetType().Name} is not registered in AuditActionMap.");

            var mapped = Assert.Single(actionMap.Map(domainEvent));
            var serialized = writer.Write(mapped.Event, auditContext, FixedNow);

            Assert.Equal(
                0,
                serialized.DroppedFieldCount);
            Assert.Equal(ShopId, serialized.ShopId);
        }
    }

    [Fact]
    public async Task SupplierBill_RecordAndVoid_CaptureAuditFactsWithoutLeakingPersonalData()
    {
        var harness = CreateSut();
        await using var context = harness.Context;

        var supplier = CreateRegularSupplier();
        var input = new SupplierBillInput(
            SupplierBillDocumentType.Invoice,
            SupplierBillSource.Standalone,
            "SUP/26-27/0042",
            FixedDate,
            FixedDate,
            new GstReturnMonth(202612),
            TaxRegime.Regular,
            "29AAPFU0939F1ZR",
            "29",
            "29",
            ReverseCharge: false,
            RoundOff: 0m,
            DocumentTotal: 1180m,
            Notes: "Commercial note",
            PayableEffect: SupplierBillPayableEffect.Posted);
        var line = new SupplierBillLineInput(
            null,
            ItemId,
            null,
            "Rice 25kg",
            "1006",
            "KGS",
            10m,
            GstSupplyClass.Taxable,
            1000m,
            18m,
            0m,
            new GstInwardTaxAmounts(0m, 90m, 90m, 0m),
            ItcEligibility.Eligible,
            ItcNature.Inputs);

        var bill = SupplierBill.Record(supplier, input, [line], null, ActorId, FixedNow).Value;
        context.SupplierBills.Add(bill);
        await context.SaveChangesAsync();

        var voided = bill.Void("Duplicate supplier entry", ActorId, FixedNow.AddMinutes(5));
        Assert.False(voided.IsError);
        await context.SaveChangesAsync();

        var rows = await ReadOutboxAsync(context);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.DoesNotContain("Ramesh Personal Contact", row.Payload, StringComparison.Ordinal));
        Assert.All(rows, row => Assert.DoesNotContain("9876543210", row.Payload, StringComparison.Ordinal));

        using var bookedDoc = JsonDocument.Parse(rows[0].Payload);
        Assert.Equal(AuditActions.SupplierBillBooked, bookedDoc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Fact", bookedDoc.RootElement.GetProperty("category").GetString());
        var bookedSummary = bookedDoc.RootElement.GetProperty("summary");
        Assert.Equal("SUP/26-27/0042", bookedSummary.GetProperty("documentNumber").GetString());
        Assert.Equal("1180", bookedSummary.GetProperty("documentTotal").GetString());
        Assert.Equal("1", bookedSummary.GetProperty("lineCount").GetString());

        using var voidDoc = JsonDocument.Parse(rows[1].Payload);
        Assert.Equal(AuditActions.SupplierBillVoided, voidDoc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Duplicate supplier entry", voidDoc.RootElement.GetProperty("summary").GetProperty("voidReason").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task SupplierReturnAndPurchaseReceipts_CaptureRecordedCreditAcceptedReversedAndCostCorrected()
    {
        var harness = CreateSut();
        await using var context = harness.Context;

        var supplierId = Guid.NewGuid();
        var receiptValueId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        var supplierReturn = SupplierReturn.Create(
            ShopId,
            supplierId,
            "SR-2026-001",
            "Damaged cartons on arrival",
            ActorId,
            FixedNow,
            FixedDate,
            "Asia/Kolkata",
            "Main Shop",
            "Private Supplier Name").Value;
        var returnLine = SupplierReturnLine.Create(
            ShopId,
            supplierReturn.Id,
            receiptValueId,
            batchId,
            ItemId,
            null,
            2m,
            200m,
            10m,
            1000m,
            "Rice",
            "KGS",
            null,
            Guid.NewGuid()).Value;
        Assert.False(supplierReturn.AddLine(returnLine).IsError);
        context.SupplierReturns.Add(supplierReturn);
        await context.SaveChangesAsync();

        var credit = SupplierReturnCredit.Create(
            ShopId,
            supplierReturn.Id,
            ActorId,
            FixedNow.AddHours(1),
            FixedDate,
            "Asia/Kolkata",
            "Credit note received",
            "CN-77").Value;
        var creditLineResult = SupplierReturnCreditLine.Create(ShopId, credit.Id, returnLine.Id, receiptValueId, 180m, Guid.NewGuid());
        Assert.False(creditLineResult.IsError);
        Assert.False(credit.AddLine(creditLineResult.Value).IsError);
        Assert.False(supplierReturn.AcceptCredit(credit).IsError);
        context.SupplierReturnCredits.Add(credit);
        await context.SaveChangesAsync();

        var reversal = PurchaseReceiptReversal.Create(
            ShopId,
            receiptValueId,
            null,
            ActorId,
            "Wrong lot received",
            FixedNow,
            FixedDate,
            "Asia/Kolkata",
            5m,
            500m,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "RR-001").Value;
        context.PurchaseReceiptReversals.Add(reversal);
        await context.SaveChangesAsync();

        var costAdjustment = PurchaseReceiptCostAdjustment.Create(
            ShopId,
            receiptValueId,
            batchId,
            1000m,
            1150m,
            "Freight included on invoice",
            Guid.NewGuid(),
            FixedNow,
            ActorId).Value;
        context.PurchaseReceiptCostAdjustments.Add(costAdjustment);
        await context.SaveChangesAsync();

        var rows = await ReadOutboxAsync(context);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.DoesNotContain("Private Supplier Name", row.Payload, StringComparison.Ordinal));

        var actions = rows.Select(ReadAction).ToList();
        Assert.Equal(
            [
                AuditActions.SupplierReturnRecorded,
                AuditActions.SupplierReturnCreditAccepted,
                AuditActions.PurchaseReceiptReversed,
                AuditActions.PurchaseReceiptCostCorrected,
            ],
            actions);

        using var creditDoc = JsonDocument.Parse(rows[1].Payload);
        Assert.Equal("180", creditDoc.RootElement.GetProperty("summary").GetProperty("acceptedAmount").GetString());

        using var costDoc = JsonDocument.Parse(rows[3].Payload);
        Assert.Equal("150", costDoc.RootElement.GetProperty("summary").GetProperty("delta").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task PurchaseOrder_FullLifecycleEmitsOneEventPerRootOperationWithoutLeakingSupplierName()
    {
        var harness = CreateSut();
        await using var context = harness.Context;

        var supplierId = Guid.NewGuid();
        var po = PurchaseOrder.CreateDraft(
            ShopId,
            "PO-2026-0001",
            supplierId,
            FixedDate,
            FixedDate.AddDays(3),
            "REF-1",
            null,
            supplierName: "Secret Individual Supplier");
        context.PurchaseOrders.Add(po);
        await context.SaveChangesAsync();

        po.UpdateDraft(supplierId, FixedDate, FixedDate.AddDays(4), "REF-2", null, [(ItemId, "Rice", 10, 50m)]);
        context.PurchaseOrderLines.AddRange(po.Lines);
        await context.SaveChangesAsync();

        po.Place(supplierId);
        await context.SaveChangesAsync();

        var poLine = Assert.Single(po.Lines);
        var receipt = PurchaseOrderReceipt.Create(ShopId, po.Id, "POR-2026-0001", FixedNow, "DC-1", null, ActorId);
        receipt.AddLine(poLine.Id, ItemId, Guid.NewGuid(), Guid.NewGuid(), 4m, 200m, 70m, 65m, 5m, true, false);
        receipt.AddLine(poLine.Id, ItemId, Guid.NewGuid(), Guid.NewGuid(), 2m, 100m, 70m, 65m, 5m, true, false);
        po.ApplyReceipt(poLine.Id, 4);
        po.ApplyReceipt(poLine.Id, 2);
        po.AddReceipt(receipt);
        context.PurchaseOrderReceipts.Add(receipt);
        await context.SaveChangesAsync();

        po.Close(ActorId, "Remaining quantity discontinued", FixedNow.AddDays(1));
        await context.SaveChangesAsync();

        var cancelledPo = PurchaseOrder.CreateDraft(ShopId, "PO-2026-0002", supplierId, FixedDate, null, null, null);
        cancelledPo.AddLine(ItemId, "Sugar", 5, 40m);
        cancelledPo.Place(supplierId);
        cancelledPo.Cancel("Supplier out of stock");
        context.PurchaseOrders.Add(cancelledPo);

        var deletedDraft = PurchaseOrder.CreateDraft(ShopId, "PO-2026-0003", supplierId, FixedDate, null, null, null);
        context.PurchaseOrders.Add(deletedDraft);
        await context.SaveChangesAsync();

        deletedDraft.MarkDraftDeleted();
        context.PurchaseOrders.Remove(deletedDraft);
        await context.SaveChangesAsync();

        var rows = await ReadOutboxAsync(context);
        Assert.All(rows, row => Assert.DoesNotContain("Secret Individual Supplier", row.Payload, StringComparison.Ordinal));

        var actions = rows.Select(ReadAction).ToList();
        Assert.Contains(AuditActions.PurchaseOrderCreated, actions);
        Assert.Contains(AuditActions.PurchaseOrderUpdated, actions);
        Assert.Contains(AuditActions.PurchaseOrderPlaced, actions);
        Assert.Single(actions, action => action == AuditActions.PurchaseOrderReceived);
        Assert.Contains(AuditActions.PurchaseOrderClosed, actions);
        Assert.Contains(AuditActions.PurchaseOrderCancelled, actions);
        Assert.Contains(AuditActions.PurchaseOrderDeleted, actions);

        var receiptRow = rows.Single(row => ReadAction(row) == AuditActions.PurchaseOrderReceived);
        using var receiptDoc = JsonDocument.Parse(receiptRow.Payload);
        var summary = receiptDoc.RootElement.GetProperty("summary");
        Assert.Equal("2", summary.GetProperty("lineCount").GetString());
        Assert.Equal("6", summary.GetProperty("totalQuantity").GetString());
        Assert.Equal("300", summary.GetProperty("totalPurchaseCost").GetString());
        Assert.Equal("PartiallyReceived", summary.GetProperty("status").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task Expense_RecordCorrectionAndSupplierPayment_AvoidDuplicatesAndPersonalPayeeNames()
    {
        var harness = CreateSut();
        await using var context = harness.Context;

        var original = Expense.Create(ShopId, CategoryId, 450m, "Sunil Electrician", "Wiring", FixedDate, ActorId);
        context.Expenses.Add(original);
        await context.SaveChangesAsync();

        original.MarkVoided();
        var corrected = Expense.CreateCorrection(
            ShopId,
            CategoryId,
            500m,
            "Sunil Electrician",
            "Corrected bill",
            FixedDate,
            ActorId,
            original.Id);
        context.Expenses.Add(corrected);

        var settlementExpense = Expense.CreateFromSupplierPayment(
            ShopId,
            CategoryId,
            1200m,
            "Supplier Contact",
            "Settlement",
            FixedDate,
            ActorId,
            Guid.NewGuid());
        context.Expenses.Add(settlementExpense);
        await context.SaveChangesAsync();

        var rows = await ReadOutboxAsync(context);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.DoesNotContain("Sunil Electrician", row.Payload, StringComparison.Ordinal));
        Assert.All(rows, row => Assert.DoesNotContain("Supplier Contact", row.Payload, StringComparison.Ordinal));
        Assert.Equal([AuditActions.ExpenseRecorded, AuditActions.ExpenseCorrected], rows.Select(ReadAction).ToList());

        using var correctionDoc = JsonDocument.Parse(rows[1].Payload);
        Assert.Equal(
            original.Id.ToString("D"),
            correctionDoc.RootElement.GetProperty("summary").GetProperty("originalExpenseId").GetString());
    }

    [Fact]
    public async Task StockOperations_AdjustmentsCountsDispositionsAndBatchChanges_CaptureAuditFacts()
    {
        var harness = CreateSut();
        await using var context = harness.Context;

        var batch = InventoryBatch.Create(
            ShopId,
            ItemId,
            "B-100",
            20m,
            50m,
            100m,
            90m,
            12m,
            true,
            FixedDate.AddMonths(2),
            FixedDate.AddMonths(-1),
            Guid.NewGuid(),
            ActorId).Value;
        context.InventoryBatches.Add(batch);
        await context.SaveChangesAsync();

        var adjustment = InventoryAdjustment.Create(
            ShopId,
            ItemId,
            batch.Id,
            "ADJ-001",
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            2m,
            50m,
            100m,
            20m,
            18m,
            20m,
            18m,
            FixedNow,
            ActorId,
            "Torn bags",
            ActorId).Value;
        context.InventoryAdjustments.Add(adjustment);
        await context.SaveChangesAsync();

        Assert.False(adjustment.Void(FixedNow.AddMinutes(10), ActorId, "Counted wrongly", Guid.NewGuid()).IsError);

        var stockCount = StockCount.Create(
            ShopId,
            ItemId,
            batch.Id,
            1,
            18m,
            18m,
            "Cycle check confirmed",
            FixedNow,
            ActorId,
            null,
            null).Value;
        context.StockCounts.Add(stockCount);

        var policy = new ExpiryPolicy(1, ExpiryMode.Warn, true, true, 30, true);
        var quarantine = BatchDispositionChange.Quarantine(
            batch,
            "SaleReturn",
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            3m,
            "Expiry.Expired",
            policy,
            FixedDate,
            ActorId,
            FixedNow);
        var disposed = BatchDispositionChange.Consume(
            quarantine,
            "Dispose",
            3m,
            "Expired goods destroyed",
            Guid.NewGuid(),
            adjustment.Id,
            FixedDate,
            ActorId,
            FixedNow.AddMinutes(5));
        context.BatchDispositionChanges.AddRange(quarantine, disposed);

        var previousPricing = BatchPricing.Of(batch);
        var revisedTerms = batch.ReviseRetailTerms(
            "B-100",
            110m,
            95m,
            18m,
            true,
            FixedDate.AddMonths(3),
            FixedDate.AddMonths(-1),
            ActorId);
        Assert.False(revisedTerms.IsError);
        var priceRevision = BatchPriceRevision.Create(batch, previousPricing, "Supplier MRP hike", FixedNow, ActorId).Value;
        var expiryRevision = BatchExpiryRevision.Create(
            batch,
            FixedDate.AddMonths(4),
            FixedDate.AddMonths(-1),
            ActorId,
            "Corrected label",
            FixedNow,
            2);
        context.BatchPriceRevisions.Add(priceRevision);
        context.BatchExpiryRevisions.Add(expiryRevision);

        batch.AssignSupplier(Guid.NewGuid(), ActorId);
        batch.Void(ActorId);
        await context.SaveChangesAsync();

        var rows = await ReadOutboxAsync(context);
        var actions = rows.Select(ReadAction).ToList();
        Assert.Contains(AuditActions.InventoryAdjustmentRecorded, actions);
        Assert.Contains(AuditActions.InventoryAdjustmentVoided, actions);
        Assert.Contains(AuditActions.StockCountRecorded, actions);
        Assert.Equal(2, actions.Count(action => action == AuditActions.BatchDispositionRecorded));
        Assert.Contains(AuditActions.InventoryBatchPricingChanged, actions);
        Assert.Contains(AuditActions.InventoryBatchExpiryRevised, actions);
        Assert.Contains(AuditActions.InventoryBatchSupplierReassigned, actions);
        Assert.Contains(AuditActions.InventoryBatchVoided, actions);

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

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

    private static IReadOnlyList<IDomainEvent> CreateAllSampleDomainEvents() =>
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
        var context = new ApplicationDbContext(options, messageBus: bus, auditStagingBuffer: buffer);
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
