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

public sealed partial class AuditSlice2cOperationsTests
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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task SupplierBill_RecordAndVoid_CaptureAuditFactsWithoutLeakingPersonalData()
#pragma warning restore CA1506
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

        AddReceiptReversal(context, receiptValueId);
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

        await VerifySupplierAuditsAsync(harness, context);
    }

    private static void AddReceiptReversal(ApplicationDbContext context, Guid receiptValueId)
    {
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
    }

    private static async Task VerifySupplierAuditsAsync(CaptureHarness harness, ApplicationDbContext context)
    {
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

        VerifyQuarantineAudits(context, batch, adjustment);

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

    private static void VerifyQuarantineAudits(
        ApplicationDbContext context,
        InventoryBatch batch,
        InventoryAdjustment adjustment)
    {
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
    }
}
