using System.Text.Json;
using Intelibill.Api.Services.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using System.Security.Claims;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class AuditSlice2bSalesTests
#pragma warning restore CA1506
{
    private static readonly Guid ShopA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid CustomerId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ItemId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid BatchId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 30, 0, TimeSpan.Zero);
    private static readonly BusinessDay Day = new(new DateOnly(2026, 12, 8), BusinessTimeZones.DefaultId);

    [Fact]
    public void AutoDiscovery_MapsEverySalesMoneyAndOfflineDomainEventWithZeroDroppedFields()
    {
        var services = new ServiceCollection();
        services.AddAuditCapture();
        using var provider = services.BuildServiceProvider();

        var actionMap = provider.GetRequiredService<AuditActionMap>();
        var classifier = provider.GetRequiredService<IAuditFieldClassifier>();
        var writer = new AuditEventWriter(fieldClassifier: classifier);
        var context = Substitute.For<IAuditContext>();
        context.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(new AuditActor(AuditActorKind.User, UserId, "Owner", null));

        var sampleEvents = CreateSampleEvents();
        foreach (var (domainEvent, expectedAction) in sampleEvents)
        {
#pragma warning disable xUnit2032 // Keep the original assertion and its failure diagnostics.
            Assert.IsAssignableFrom<IAuditOnlyDomainEvent>(domainEvent);
#pragma warning restore xUnit2032
            Assert.True(actionMap.IsMappedOrIgnored(domainEvent.GetType()));

            var mapped = Assert.Single(actionMap.Map(domainEvent));
            Assert.Equal(expectedAction, mapped.Event.Action);
            Assert.Equal(AuditCategory.Fact, mapped.Event.Category);
            Assert.Equal(ShopA, mapped.Event.ShopId);

            var serialized = writer.Write(mapped.Event, context, Now);
            Assert.Equal(0, serialized.DroppedFieldCount);
        }
    }

    [Fact]
    public async Task OnlineSale_RecordCreditOverrideAndCancel_CapturesFactEventsWithoutPersonalDataOrBusPublish()
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        var sale = CreateOnlineSale(invoiceNumber: "INV/26-27/000101", dueAmount: 400m, paidAmount: 600m);
        sale.RecordCreditOverride("Trusted long-term buyer", UserId, 12500.50m, 10000m);
        context.Sales.Add(sale);
        await context.SaveChangesAsync();

        var seller = new InvoiceSeller("Main Shop", "Main Shop", "1 MG Road", "29", "Karnataka", null, TaxRegime.Unregistered);
        var buyer = new InvoiceBuyer("Asha Verma", "9876543210", "Bengaluru", null, "29", "Karnataka");
        var cancelLine = new SaleCancellationLineInput(
            ShopA,
            sale.Id,
            sale.Items[0].Id,
            ItemId,
            BatchId,
            Guid.NewGuid(),
            1m,
            "Basmati Rice",
            "KGS",
            700m,
            1000.00m,
            700m);
        var cancellation = SaleCancellation.Record(new SaleCancellationInput(
            ShopA,
            sale.Id,
            UserId,
            "cancel-op-101",
            "Customer changed mind",
            Now.AddMinutes(5),
            Day.Date,
            Day.TimeZoneId,
            sale.InvoiceNumber,
            sale.BusinessDate,
            1000.00m,
            1000.00m,
            0m,
            400m,
            600m,
            Guid.NewGuid(),
            seller,
            buyer,
            true,
            true,
            [cancelLine])).Value;
        Assert.False(sale.MarkCancelled().IsError);
        context.SaleCancellations.Add(cancellation);
        await context.SaveChangesAsync();

        await VerifyCancellationAuditAsync(harness, context, sale, cancellation);
    }

    private static async Task VerifyCancellationAuditAsync(
        CaptureHarness harness,
        ApplicationDbContext context,
        Sale sale,
        SaleCancellation cancellation)
    {
        var rows = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(ShopA, row.ShopId);
            Assert.DoesNotContain("Asha Verma", row.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain("9876543210", row.Payload, StringComparison.Ordinal);
        });

        using var recordedDoc = JsonDocument.Parse(rows[0].Payload);
        AssertFactEnvelope(recordedDoc.RootElement, AuditActions.SaleRecorded, "Sale", sale.Id);
        var recordedSummary = recordedDoc.RootElement.GetProperty("summary");
        Assert.Equal("INV/26-27/000101", recordedSummary.GetProperty("documentNumber").GetString());
        Assert.Equal("1000.00", recordedSummary.GetProperty("total").GetString());
        Assert.Equal("600", recordedSummary.GetProperty("paidAmount").GetString());
        Assert.Equal("400", recordedSummary.GetProperty("dueAmount").GetString());
        Assert.Equal("1", recordedSummary.GetProperty("lineCount").GetString());

        using var overrideDoc = JsonDocument.Parse(rows[1].Payload);
        AssertFactEnvelope(overrideDoc.RootElement, AuditActions.SaleCreditLimitOverridden, "Sale", sale.Id);
        var overrideSummary = overrideDoc.RootElement.GetProperty("summary");
        Assert.Equal("12500.50", overrideSummary.GetProperty("observedExposure").GetString());
        Assert.Equal("10000", overrideSummary.GetProperty("creditLimit").GetString());
        Assert.Equal("Trusted long-term buyer", overrideSummary.GetProperty("reason").GetString());

        using var cancelledDoc = JsonDocument.Parse(rows[2].Payload);
        AssertFactEnvelope(cancelledDoc.RootElement, AuditActions.SaleCancelled, "Sale", sale.Id);
        var cancelSummary = cancelledDoc.RootElement.GetProperty("summary");
        Assert.Equal(cancellation.Id.ToString("D"), cancelSummary.GetProperty("cancellationId").GetString());
        Assert.Equal("Customer changed mind", cancelSummary.GetProperty("reason").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task SaleReturn_RecordAndVoid_CapturesFactEventsWithoutBusPublish()
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        var saleId = Guid.NewGuid();
        var saleItemId = Guid.NewGuid();
        var line = new SaleReturnLineInput(
            ShopA,
            saleItemId,
            1m,
            SaleReturnCondition.Restockable,
            700m,
            1000m,
            18m,
            true,
            1000m,
            1000m,
            847.46m,
            152.54m,
            null);

        var saleReturn = SaleReturn.Record(
            ShopA,
            saleId,
            "RET/26-27/000007",
            Now,
            Day,
            UserId,
            "Damaged seal",
            1000m,
            250m,
            750m,
            ReturnPayoutDestination.CreditNote,
            847.46m,
            152.54m,
            null,
            null,
            [line]).Value;

        context.SaleReturns.Add(saleReturn);
        await context.SaveChangesAsync();

        var voided = saleReturn.Void(Now.AddHours(1), Day.Date, UserId, "Entered against wrong bill");
        Assert.False(voided.IsError);
        await context.SaveChangesAsync();

        var rows = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, rows.Count);

        using var recordedDoc = JsonDocument.Parse(rows[0].Payload);
        AssertFactEnvelope(recordedDoc.RootElement, AuditActions.SaleReturnRecorded, "SaleReturn", saleReturn.Id);
        var recSummary = recordedDoc.RootElement.GetProperty("summary");
        Assert.Equal("RET/26-27/000007", recSummary.GetProperty("documentNumber").GetString());
        Assert.Equal(saleId.ToString("D"), recSummary.GetProperty("saleId").GetString());
        Assert.Equal("1000", recSummary.GetProperty("totalRefund").GetString());
        Assert.Equal("CreditNote", recSummary.GetProperty("payoutDestination").GetString());

        using var voidedDoc = JsonDocument.Parse(rows[1].Payload);
        AssertFactEnvelope(voidedDoc.RootElement, AuditActions.SaleReturnVoided, "SaleReturn", saleReturn.Id);
        var voidSummary = voidedDoc.RootElement.GetProperty("summary");
        Assert.Equal("Entered against wrong bill", voidSummary.GetProperty("reason").GetString());
        Assert.Equal("2026-12-08", voidSummary.GetProperty("voidedBusinessDate").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task CreditNote_IssueRedeemAndVoid_CapturesFactEventsWithoutCredentialFieldDrops()
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        var saleReturnId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var note = CreditNote.Issue(ShopA, saleReturnId, 500m, "Return store credit", "CN-2627-0001", Now.AddDays(30), CustomerId).Value;
        context.CreditNotes.Add(note);
        await context.SaveChangesAsync();

        var redemption = note.Redeem(ShopA, saleId, 200m).Value;
        context.CreditNoteRedemptions.Add(redemption);
        await context.SaveChangesAsync();

        var secondNote = CreditNote.Issue(ShopA, saleReturnId, 300m, "Return store credit", "CN-2627-0002", null, CustomerId).Value;
        context.CreditNotes.Add(secondNote);
        await context.SaveChangesAsync();

        var voided = secondNote.Void("Return voided", Now.AddMinutes(5));
        Assert.False(voided.IsError);
        await context.SaveChangesAsync();

        var rows = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(4, rows.Count);

        using var issuedDoc = JsonDocument.Parse(rows[0].Payload);
        AssertFactEnvelope(issuedDoc.RootElement, AuditActions.CreditNoteIssued, "CreditNote", note.Id);
        Assert.Equal("CN-2627-0001", issuedDoc.RootElement.GetProperty("summary").GetProperty("documentNumber").GetString());
        Assert.Equal("500", issuedDoc.RootElement.GetProperty("summary").GetProperty("amount").GetString());

        using var redeemedDoc = JsonDocument.Parse(rows[1].Payload);
        AssertFactEnvelope(redeemedDoc.RootElement, AuditActions.CreditNoteRedeemed, "CreditNote", note.Id);
        var redeemSummary = redeemedDoc.RootElement.GetProperty("summary");
        Assert.Equal("CN-2627-0001", redeemSummary.GetProperty("documentNumber").GetString());
        Assert.Equal(redemption.Id.ToString("D"), redeemSummary.GetProperty("redemptionId").GetString());
        Assert.Equal("200", redeemSummary.GetProperty("amount").GetString());
        Assert.Equal("300", redeemSummary.GetProperty("remainingBalance").GetString());

        using var voidedDoc = JsonDocument.Parse(rows[3].Payload);
        AssertFactEnvelope(voidedDoc.RootElement, AuditActions.CreditNoteVoided, "CreditNote", secondNote.Id);
        var voidSummary = voidedDoc.RootElement.GetProperty("summary");
        Assert.Equal("CN-2627-0002", voidSummary.GetProperty("documentNumber").GetString());
        Assert.Equal("300", voidSummary.GetProperty("voidedBalance").GetString());
        Assert.Equal("Return voided", voidSummary.GetProperty("reason").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task PaymentReceipt_AllocationAndReversal_CapturesReceiptAllocatedReversedAndReleasedEvents()
#pragma warning restore CA1506
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        var ledgerEntryId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var receipt = PaymentReceipt.Record(
            ShopA,
            PaymentPartyType.Customer,
            CustomerId,
            750.25m,
            ReceiptTenderMethod.Upi,
            null,
            "UTR-9876543210",
            Day.Date,
            Now,
            "Paid by Asha Verma 9876543210",
            ledgerEntryId,
            null,
            UserId).Value;
        var allocation = PaymentAllocation.Create(receipt, saleId, 500m, UserId).Value;

        context.PaymentReceipts.Add(receipt);
        context.PaymentAllocations.Add(allocation);
        await context.SaveChangesAsync();

        var reversal = PaymentReversal.Create(
            receipt,
            "Duplicate UPI entry",
            Guid.NewGuid(),
            Day.Date,
            UserId,
            null,
            [allocation]).Value;
        context.PaymentReversals.Add(reversal);
        await context.SaveChangesAsync();

        var rows = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.DoesNotContain("Asha Verma", row.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain("9876543210", row.Payload, StringComparison.Ordinal);
        });

        using var receiptDoc = JsonDocument.Parse(rows[0].Payload);
        AssertFactEnvelope(receiptDoc.RootElement, AuditActions.PaymentReceiptRecorded, "PaymentReceipt", receipt.Id);
        Assert.Equal("750.25", receiptDoc.RootElement.GetProperty("summary").GetProperty("amount").GetString());
        Assert.Equal("Upi", receiptDoc.RootElement.GetProperty("summary").GetProperty("method").GetString());

        using var allocationDoc = JsonDocument.Parse(rows[1].Payload);
        AssertFactEnvelope(allocationDoc.RootElement, AuditActions.PaymentAllocationCreated, "PaymentAllocation", allocation.Id);
        Assert.Equal(receipt.Id.ToString("D"), allocationDoc.RootElement.GetProperty("summary").GetProperty("receiptId").GetString());
        Assert.Equal("500", allocationDoc.RootElement.GetProperty("summary").GetProperty("amount").GetString());

        using var reversedDoc = JsonDocument.Parse(rows[2].Payload);
        AssertFactEnvelope(reversedDoc.RootElement, AuditActions.PaymentReceiptReversed, "PaymentReceipt", receipt.Id);
        Assert.Equal(reversal.Id.ToString("D"), reversedDoc.RootElement.GetProperty("summary").GetProperty("reversalId").GetString());
        Assert.Equal("Duplicate UPI entry", reversedDoc.RootElement.GetProperty("summary").GetProperty("reason").GetString());

        using var releasedDoc = JsonDocument.Parse(rows[3].Payload);
        AssertFactEnvelope(releasedDoc.RootElement, AuditActions.PaymentAllocationReleased, "PaymentAllocation", allocation.Id);
        var releaseSummary = releasedDoc.RootElement.GetProperty("summary");
        Assert.Equal(reversal.Id.ToString("D"), releaseSummary.GetProperty("reversalId").GetString());
        Assert.Equal(saleId.ToString("D"), releaseSummary.GetProperty("targetId").GetString());
        Assert.Equal("500", releaseSummary.GetProperty("amount").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }

    [Fact]
    public async Task OfflineSyncAndReconciliationLifecycle_CapturesDeviceActorForSyncAndUserActorForResolution()
    {
        var harness = CreateHarness();
        await using var context = harness.Context;

        ReconciliationIssue issue;
        Sale offlineSale;
        OfflineSubmission submission;
        using (harness.ActorScope.UseDevice(UserId, "Staff", "pos-tablet-07"))
        {
            submission = OfflineSubmission.Record(
                ShopA,
                "pos-tablet-07",
                "client-sale-42",
                "INV/26-27/000900",
                new string('a', 64),
                "{\"invoice\":\"INV/26-27/000900\"}",
                Now.AddMinutes(-15),
                Now,
                OfflineSubmissionSource.Sync,
                UserId,
                UserId,
                UserId,
                null,
                null);
            // Calling EmitReceivedEvent again must not duplicate the domain event.
            submission.EmitReceivedEvent();

            offlineSale = CreateOfflineSale("INV/26-27/000900", "pos-tablet-07", "client-sale-42");
            issue = ReconciliationIssue.Create(
                ShopA,
                offlineSale.Id,
                "client-sale-42",
                "pos-tablet-07",
                ReconciliationIssueType.StockVariance,
                "Offline.StockShortfall",
                "Printed 5, available 3",
                UserId,
                invoiceNumber: "INV/26-27/000900",
                offlineSubmissionId: submission.Id);

            context.OfflineSubmissions.Add(submission);
            context.Sales.Add(offlineSale);
            context.ReconciliationIssues.Add(issue);
            await context.SaveChangesAsync();
        }

        // Outside device scope, reviewer escalates and closes the reconciliation case as User.
        Assert.False(issue.Escalate(UserId, Now.AddMinutes(5)).IsError);
        await context.SaveChangesAsync();

        Assert.False(issue.Close(
            ReconciliationAction.AcknowledgeVariance,
            UserId,
            Now.AddMinutes(10),
            "Counted and reconciled shelf stock",
            linkedOperationId: null,
            stockTransactionId: null).IsError);
        await context.SaveChangesAsync();

        var rows = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(5, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.DoesNotContain("Asha Verma", row.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain("9876543210", row.Payload, StringComparison.Ordinal);
        });

        using var subDoc = JsonDocument.Parse(rows[0].Payload);
        AssertFactEnvelope(subDoc.RootElement, AuditActions.OfflineSubmissionReceived, "OfflineSubmission", submission.Id);
        AssertActor(subDoc.RootElement, "Device", UserId, "Staff", "pos-tablet-07");

        using var invDoc = JsonDocument.Parse(rows[1].Payload);
        AssertFactEnvelope(invDoc.RootElement, AuditActions.OfflineInvoicePosted, "Sale", offlineSale.Id);
        AssertActor(invDoc.RootElement, "Device", UserId, "Staff", "pos-tablet-07");
        Assert.Equal("pos-tablet-07", invDoc.RootElement.GetProperty("summary").GetProperty("deviceId").GetString());

        await AssertReconciliationAuditAsync(harness, issue, rows);
    }

    private static async Task AssertReconciliationAuditAsync(
        CaptureHarness harness,
        ReconciliationIssue issue,
        List<Intelibill.Infrastructure.Data.Audit.AuditOutboxEntry> rows)
    {
        using var raisedDoc = JsonDocument.Parse(rows[2].Payload);
        AssertFactEnvelope(raisedDoc.RootElement, AuditActions.ReconciliationIssueRaised, "ReconciliationIssue", issue.Id);
        AssertActor(raisedDoc.RootElement, "Device", UserId, "Staff", "pos-tablet-07");
        Assert.Equal("Offline.StockShortfall", raisedDoc.RootElement.GetProperty("summary").GetProperty("issueCode").GetString());

        using var escalatedDoc = JsonDocument.Parse(rows[3].Payload);
        AssertFactEnvelope(escalatedDoc.RootElement, AuditActions.ReconciliationCaseEscalated, "ReconciliationIssue", issue.Id);
        AssertActor(escalatedDoc.RootElement, "User", UserId, "Owner", null);

        using var resolvedDoc = JsonDocument.Parse(rows[4].Payload);
        AssertFactEnvelope(resolvedDoc.RootElement, AuditActions.ReconciliationCaseResolved, "ReconciliationIssue", issue.Id);
        AssertActor(resolvedDoc.RootElement, "User", UserId, "Owner", null);
        var resolvedSummary = resolvedDoc.RootElement.GetProperty("summary");
        Assert.Equal("AcknowledgeVariance", resolvedSummary.GetProperty("resolution").GetString());
        Assert.Equal("Counted and reconciled shelf stock", resolvedSummary.GetProperty("reason").GetString());

        await harness.MessageBus.DidNotReceiveWithAnyArgs().PublishAsync(Arg.Any<object>());
    }
}
