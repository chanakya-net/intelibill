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

public sealed partial class AuditSlice2bSalesTests
{
    private static IReadOnlyList<(IDomainEvent Event, string Action)> CreateSampleEvents() =>
    [
        .. SaleAndPaymentEvents(),
        .. OfflineReconciliationEvents(),
    ];

    private static IReadOnlyList<(IDomainEvent Event, string Action)> SaleAndPaymentEvents() =>
    [
        (new SaleRecordedDomainEvent(ShopA, Guid.NewGuid(), "INV-1", 100m, 18m, 100m, 0m, 0m, PaymentMethod.Cash, 1, Day.Date),
            AuditActions.SaleRecorded),
        (new SaleCancelledDomainEvent(ShopA, Guid.NewGuid(), Guid.NewGuid(), "INV-1", 100m, 100m, 0m, "Mistake"),
            AuditActions.SaleCancelled),
        (new SaleCreditLimitOverriddenDomainEvent(ShopA, Guid.NewGuid(), "INV-1", CustomerId, 5000m, 4000m, 1000m, "Approved"),
            AuditActions.SaleCreditLimitOverridden),
        (new SaleReturnRecordedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                Guid.NewGuid(),
                "RET-1",
                100m,
                0m,
                100m,
                ReturnPayoutDestination.Refund,
                18m,
                1,
                Day.Date),
            AuditActions.SaleReturnRecorded),
        (new SaleReturnVoidedDomainEvent(ShopA, Guid.NewGuid(), Guid.NewGuid(), "RET-1", 100m, "Wrong invoice", Day.Date),
            AuditActions.SaleReturnVoided),
        (new CreditNoteIssuedDomainEvent(ShopA, Guid.NewGuid(), Guid.NewGuid(), "CN-1", 100m, "Store credit", Now.AddDays(30)),
            AuditActions.CreditNoteIssued),
        (new CreditNoteRedeemedDomainEvent(ShopA, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "CN-1", 40m, 60m),
            AuditActions.CreditNoteRedeemed),
        (new CreditNoteVoidedDomainEvent(ShopA, Guid.NewGuid(), Guid.NewGuid(), "CN-1", 100m, 100m, "Voided"),
            AuditActions.CreditNoteVoided),
        (new PaymentReceiptRecordedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                PaymentPartyType.Customer,
                CustomerId,
                200m,
                ReceiptTenderMethod.Cash,
                Day.Date,
                null),
            AuditActions.PaymentReceiptRecorded),
        (new PaymentReceiptReversedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                Guid.NewGuid(),
                PaymentPartyType.Customer,
                CustomerId,
                200m,
                "Duplicate",
                Day.Date),
            AuditActions.PaymentReceiptReversed),
        (new PaymentAllocationCreatedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                Guid.NewGuid(),
                PaymentAllocationTargetType.CustomerInvoice,
                Guid.NewGuid(),
                200m),
            AuditActions.PaymentAllocationCreated),
        (new PaymentAllocationReleasedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                PaymentAllocationTargetType.CustomerInvoice,
                Guid.NewGuid(),
                200m,
                "Duplicate"),
            AuditActions.PaymentAllocationReleased),
    ];

    private static IReadOnlyList<(IDomainEvent Event, string Action)> OfflineReconciliationEvents() =>
    [
        (new OfflineSubmissionReceivedDomainEvent(ShopA, Guid.NewGuid(), "dev-1", "cs-1", "INV-OFF-1", OfflineSubmissionSource.Sync, Now),
            AuditActions.OfflineSubmissionReceived),
        (new OfflineInvoicePostedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                "INV-OFF-1",
                "dev-1",
                "cs-1",
                100m,
                18m,
                100m,
                0m,
                PaymentMethod.Cash,
                1,
                Day.Date),
            AuditActions.OfflineInvoicePosted),
        (new ReconciliationIssueRaisedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                null,
                Guid.NewGuid(),
                "dev-1",
                "cs-1",
                "INV-OFF-1",
                ReconciliationIssueType.StockVariance,
                "Offline.Stock"),
            AuditActions.ReconciliationIssueRaised),
        (new ReconciliationCaseEscalatedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                null,
                "dev-1",
                "cs-1",
                "INV-OFF-1",
                ReconciliationIssueType.ProvenanceReview,
                "Offline.Provenance"),
            AuditActions.ReconciliationCaseEscalated),
        (new ReconciliationCaseResolvedDomainEvent(
                ShopA,
                Guid.NewGuid(),
                null,
                "dev-1",
                "cs-1",
                "INV-OFF-1",
                ReconciliationIssueType.StockVariance,
                "Offline.Stock",
                ReconciliationAction.AcknowledgeVariance,
                "Verified",
                null,
                null),
            AuditActions.ReconciliationCaseResolved),
    ];

    private static Sale CreateOnlineSale(string invoiceNumber, decimal paidAmount, decimal dueAmount)
    {
        var line = new SaleLineInput(
            ShopA,
            SaleLineType.Goods,
            ItemId,
            BatchId,
            null,
            "Basmati Rice",
            "BAR-001",
            1m,
            700m,
            1000m,
            1100m,
            18m,
            true,
            false,
            PreTaxAmountBeforeDiscount: 847.46m,
            TaxableAmount: 847.46m,
            TaxAmount: 152.54m,
            TotalAmount: 1000.00m);

        return Sale.Record(
            ShopA,
            UserId,
            $"idem-{invoiceNumber}",
            new string('h', 64),
            invoiceNumber,
            [line],
            CustomerId,
            "Asha Verma",
            "9876543210",
            dueAmount > 0m ? PaymentMethod.Credit : PaymentMethod.Cash,
            paidAmount,
            dueAmount,
            Now,
            Day).Value;
    }

    private static Sale CreateOfflineSale(string invoiceNumber, string deviceId, string clientSaleId)
    {
        var item = SaleItem.CreateGoods(
            ShopA,
            ItemId,
            BatchId,
            "Basmati Rice",
            "BAR-001",
            1m,
            700m,
            1000m,
            1100m,
            18m,
            true,
            false,
            preTaxAmountBeforeDiscount: 847.46m,
            taxableAmount: 847.46m,
            taxAmount: 152.54m,
            totalAmount: 1000.00m);

        return Sale.Create(
            ShopA,
            UserId,
            $"offline-{clientSaleId}",
            new string('f', 64),
            invoiceNumber,
            CustomerId,
            "Asha Verma",
            "9876543210",
            PaymentMethod.Cash,
            Now,
            Day,
            1000.00m,
            0m,
            1000.00m,
            152.54m,
            [item],
            source: SaleSource.Offline,
            clientSaleId: clientSaleId,
            deviceId: deviceId,
            syncedAt: Now);
    }

    private static void AssertFactEnvelope(JsonElement root, string expectedAction, string expectedEntityType, Guid expectedEntityId)
    {
        Assert.Equal(expectedAction, root.GetProperty("action").GetString());
        Assert.Equal("Fact", root.GetProperty("category").GetString());
        Assert.Equal(ShopA.ToString("D"), root.GetProperty("shopId").GetString());
        var entity = root.GetProperty("entity");
        Assert.Equal(expectedEntityType, entity.GetProperty("type").GetString());
        Assert.Equal(expectedEntityId.ToString("D"), entity.GetProperty("id").GetString());
    }

    private static void AssertActor(
        JsonElement root,
        string expectedKind,
        Guid expectedUserId,
        string expectedRole,
        string? expectedDeviceId)
    {
        var actor = root.GetProperty("actor");
        Assert.Equal(expectedKind, actor.GetProperty("kind").GetString());
        Assert.Equal(expectedUserId.ToString("D"), actor.GetProperty("userId").GetString());
        Assert.Equal(expectedRole, actor.GetProperty("role").GetString());
        if (expectedDeviceId is null)
        {
            Assert.Equal(JsonValueKind.Null, actor.GetProperty("deviceId").ValueKind);
        }
        else
        {
            Assert.Equal(expectedDeviceId, actor.GetProperty("deviceId").GetString());
        }
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private static CaptureHarness CreateHarness()
#pragma warning restore CA1506
    {
        var services = new ServiceCollection();
        services.AddAuditCapture();
        using var provider = services.BuildServiceProvider();
        var manifest = provider.GetRequiredService<AuditManifest>();
        var actionMap = provider.GetRequiredService<AuditActionMap>();
        var classifier = provider.GetRequiredService<IAuditFieldClassifier>();

        var actorScope = new AuditActorScope();
        var session = Substitute.For<ICurrentSessionContext>();
        session.UserId.Returns(UserId);
        session.ActiveShopId.Returns(ShopA);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = "/api/sales";
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("active_shop_role", "Owner")]));
        var httpAccessor = Substitute.For<IHttpContextAccessor>();
        httpAccessor.HttpContext.Returns(httpContext);

        var auditContext = new HttpAuditContext(session, httpAccessor, actorScope);
        var buffer = new AuditStagingBuffer();
        var interceptor = new AuditCaptureInterceptor(
            auditContext,
            buffer,
            new AuditEventWriter(fieldClassifier: classifier),
            TimeProvider.System,
            manifest,
            actionMap);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-sales-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        var bus = Substitute.For<IMessageBus>();
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var context = new ApplicationDbContext(options, messageBus: bus, auditStagingBuffer: buffer);
#pragma warning restore CA2000
        return new CaptureHarness(context, actorScope, bus);
    }

    private sealed record CaptureHarness(
        ApplicationDbContext Context,
        AuditActorScope ActorScope,
        IMessageBus MessageBus);
}
