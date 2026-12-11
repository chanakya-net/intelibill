using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Application.Features.Expiry;
using System.Globalization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.SyncOfflineSales;

public partial class SyncOfflineSalesCommandHandlerTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenInvoiceAlreadyUsedByDifferentSale_ReturnsNeedsReviewAndPersistsInvoiceConflict()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine()]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);
        var existingSale = Sale.Create(
            shopId,
            actorId,
            "other-key",
            "other-hash",
            sale.InvoiceNumber,
            null,
            null,
            null,
            PaymentMethod.Cash,
            sale.SoldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(sale.SoldAt),
            118m,
            0m,
            118m,
            18m,
            [SaleItem.CreateGoods(
                shopId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                lineName: "Item",
                lineCode: "BC-001",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                false)]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        _saleRepository.GetByInvoiceNumberAsync(shopId, sale.InvoiceNumber, Arg.Any<CancellationToken>())
            .Returns(existingSale);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Contains(syncResult.Errors, error => error.Code == Errors.Sale.InvoiceNumberAlreadyUsed.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue => issue.IssueType == ReconciliationIssueType.InvoiceConflict && issue.SaleId == null),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenInvoiceOutsideActiveLeaseRange_ReturnsNeedsReviewAndPersistsInvoiceConflict()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            invoiceNumber: "INV-2025-26-000099",
            items: [CreateLine()]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId, rangeStart: 1, rangeEnd: 50));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Contains(syncResult.Errors, error => error.Code == Errors.Sale.InvoiceLeaseNotFound.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue =>
                issue.IssueType == ReconciliationIssueType.InvoiceConflict
                && issue.Code == Errors.Sale.InvoiceLeaseNotFound.Code
                && issue.SaleId == null
                && issue.ClientSaleId == sale.ClientSaleId),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenNoLeaseMatches_ReturnsNeedsReviewAndPersistsInvoiceConflict()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine()]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Contains(syncResult.Errors, error => error.Code == Errors.Sale.InvoiceLeaseNotFound.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue =>
                issue.IssueType == ReconciliationIssueType.InvoiceConflict
                && issue.Code == Errors.Sale.InvoiceLeaseNotFound.Code
                && issue.SaleId == null
                && issue.ClientSaleId == sale.ClientSaleId),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenInvoiceLeaseExpired_ReturnsNeedsReviewForHistoricalLease()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine()]) with { SoldAt = Now.AddDays(-5) };
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId, reservedAt: Now.AddDays(-10), expiresAt: Now.AddDays(-3)));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Contains(syncResult.Errors, error => error.Code == Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue =>
                issue.IssueType == ReconciliationIssueType.IssueTimingReview
                && issue.Code == Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code
                && issue.SaleId == null
                && issue.ClientSaleId == sale.ClientSaleId),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenClientSalePayloadDiffers_ReturnsNeedsReviewAndPersistsValidationConflict()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine()]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);
        var existingSale = Sale.Create(
            shopId,
            actorId,
            OfflineSaleSyncIdempotencyHasher.ComputeKey(deviceId, sale.ClientSaleId),
            "DIFFERENT-HASH",
            sale.InvoiceNumber,
            null,
            sale.CustomerName,
            sale.CustomerPhone,
            sale.PaymentMethod,
            sale.SoldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(sale.SoldAt),
            sale.PaidAmount,
            sale.DueAmount,
            sale.TotalAmount,
            sale.TotalTaxAmount,
            [SaleItem.CreateGoods(
                shopId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                lineName: "Item",
                lineCode: "BC-001",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                false)],
            source: SaleSource.Offline,
            clientSaleId: sale.ClientSaleId,
            deviceId: deviceId,
            syncedAt: DateTimeOffset.UtcNow);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        _saleRepository.GetByClientSaleIdAsync(shopId, deviceId, sale.ClientSaleId, Arg.Any<CancellationToken>())
            .Returns(existingSale);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Contains(syncResult.Errors, error => error.Code == Errors.Sale.IdempotencyConflict.Code);
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(
                issue => issue.IssueType == ReconciliationIssueType.ValidationConflict && issue.SaleId == existingSale.Id),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenDuplicate_ReturnsExistingResult()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";

        var user = User.CreateWithEmail("user@test.com", "hash", "Test", "User");
        user.AddShopMembership(ShopMembership.Create(shopId, user.Id, ShopRole.Owner, true));

        var line = CreateDuplicateOfflineLine();

        var sale = CreateDuplicateOfflineSale(actorId, line);

        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);
        var requestHash = OfflineSaleSyncIdempotencyHasher.ComputeHash(shopId, deviceId, sale);
        var persistedWarnings = new[] { "Offline stock shortage was reconciled." };

        var saleItem = CreateDuplicateSaleItem(shopId, line);

        var existingSale = Sale.Create(
            shopId,
            actorId,
            OfflineSaleSyncIdempotencyHasher.ComputeKey(deviceId, sale.ClientSaleId),
            requestHash,
            sale.InvoiceNumber,
            sale.CustomerId,
            sale.CustomerName,
            sale.CustomerPhone,
            sale.PaymentMethod,
            sale.SoldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(sale.SoldAt),
            sale.PaidAmount,
            sale.DueAmount,
            sale.TotalAmount,
            sale.TotalTaxAmount,
            [saleItem],
            subtotalBeforeDiscount: sale.SubtotalBeforeDiscount,
            totalBeforeDiscount: sale.TotalBeforeDiscount,
            totalDiscountAmount: sale.TotalDiscountAmount,
            configuredSaleRuleId: sale.ConfiguredSaleRuleId,
            configuredSaleRuleType: sale.ConfiguredSaleRuleType,
            configuredSaleRulePercentage: sale.ConfiguredSaleRulePercentage,
            configuredSaleRuleThresholdAmount: sale.ConfiguredSaleRuleThresholdAmount,
            saleDiscountOverrideType: sale.SaleDiscountOverrideType,
            saleDiscountOverrideValue: sale.SaleDiscountOverrideValue,
            source: SaleSource.Offline,
            clientSaleId: sale.ClientSaleId,
            deviceId: deviceId,
            syncedAt: DateTimeOffset.UtcNow,
            warnings: persistedWarnings);

        ConfigureDuplicateSaleReplay(shopId, actorId, deviceId, user, sale, existingSale);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var item = Assert.Single(result.Value.Results);
        Assert.Equal("duplicate", item.Status);
        Assert.Equal(existingSale.Id, item.SaleId);
        Assert.Equal(persistedWarnings, item.Warnings);
        await _saleLineValidator.DidNotReceive()
            .ValidateLinesAsync(
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private static OfflineSaleSyncLineCommand CreateDuplicateOfflineLine()
    {
        var line = new OfflineSaleSyncLineCommand(
            "BC-001",
            "B-01",
            "Rice",
            1m,
            80m,
            100m,
            120m,
            18m,
            false,
            Guid.NewGuid(),
            100m,
            0m,
            0m,
            100m,
            18m,
            118m,
            null,
            null,
            InstantDiscountType.None,
            0m,
            null);
        return line;
    }

    private static OfflineSaleSyncCommand CreateDuplicateOfflineSale(Guid actorId, OfflineSaleSyncLineCommand line)
    {
        var sale = new OfflineSaleSyncCommand(
            $"offline-{Guid.NewGuid():N}",
            "INV-2025-26-000001",
            DateTimeOffset.UtcNow,
            null,
            "Ravi",
            "+919876543210",
            PaymentMethod.Cash,
            118m,
            0m,
            100m,
            118m,
            0m,
            18m,
            118m,
            InstantDiscountType.None,
            0m,
            null,
            null,
            null,
            null,
            [line],
            CalculationVersion: 1,
            IssuedByUserId: actorId);
        return sale;
    }

    private static SaleItem CreateDuplicateSaleItem(Guid shopId, OfflineSaleSyncLineCommand line)
    {
        var saleItem = SaleItem.CreateGoods(
            shopId,
            Guid.NewGuid(),
            line.InventoryBatchId,
            lineName: line.ItemName,
            lineCode: line.Barcode,
            line.Quantity,
            line.CostPrice,
            line.SalesPrice,
            line.Mrp,
            line.TaxRatePercent,
            line.IsPriceIncludingTax,
            false,
            preTaxAmountBeforeDiscount: line.PreTaxAmountBeforeDiscount,
            itemDiscountAmount: line.ItemDiscountAmount,
            saleDiscountAmount: line.SaleDiscountAmount,
            taxableAmount: line.TaxableAmount,
            taxAmount: line.TaxAmount,
            totalAmount: line.TotalAmount,
            configuredBatchRuleId: line.ConfiguredBatchRuleId,
            configuredBatchRulePercentage: line.ConfiguredBatchRulePercentage,
            itemDiscountOverrideType: line.ItemDiscountOverrideType,
            itemDiscountOverrideValue: line.ItemDiscountOverrideValue,
            hsnCode: line.HsnCode);
        return saleItem;
    }

    private void ConfigureDuplicateSaleReplay(
        Guid shopId,
        Guid actorId,
        string deviceId,
        User user,
        OfflineSaleSyncCommand sale,
        Sale existingSale)
    {
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(user);
        StubLeases(shopId, deviceId);
        _saleRepository.GetByClientSaleIdAsync(shopId, deviceId, sale.ClientSaleId, Arg.Any<CancellationToken>())
            .Returns(existingSale);

        // The first sync stored the envelope and linked it to the sale; the resend returns that row.
        StubRecordedEnvelope(candidate =>
        {
            var stored = FirstReceipt(candidate, Now.AddDays(-1));
            stored.LinkSale(existingSale.Id);
            return stored;
        });
    }

    [Fact]
    public async Task HandleAsync_WhenOneSaleHasPayloadError_ContinuesBatch()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var invalidSale = CreateSale($"offline-{Guid.NewGuid():N}", invoiceNumber: "   ");
        var validSale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            invoiceNumber: "INV-2025-26-000001",
            items: [CreateLine(batch.Id)]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [invalidSale, validSale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Collection(
            result.Value.Results,
            first =>
            {
                Assert.Equal(invalidSale.ClientSaleId, first.ClientSaleId);
                Assert.Equal("failed", first.Status);
                Assert.Contains(first.Errors, error => error.Code == Errors.Sale.InvoiceNumberRequired.Code);
            },
            second =>
            {
                Assert.Equal(validSale.ClientSaleId, second.ClientSaleId);
                Assert.Equal("created", second.Status);
            });
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
