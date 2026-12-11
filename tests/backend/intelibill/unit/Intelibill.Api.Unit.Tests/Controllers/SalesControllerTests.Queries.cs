using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ErrorOr;
using System.Text;
using System.Text.Json;
using Intelibill.Api.Controllers;
using Intelibill.Shared.Web.Logging;
using Intelibill.Api.Unit.Tests.Logging;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Application.Features.OfflineSalesSnapshot.DTOs;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;
using Intelibill.Application.Features.Sales.Commands.ReserveInvoiceLease;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Commands.VoidSaleReturn;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Queries.SearchSellables;
using Intelibill.Application.Features.Sales.Queries.GetSaleByReturnNumber;
using Intelibill.Application.Features.Sales.Queries.GetSales;
using Intelibill.Application.Features.Sales.Queries.GetSaleDetail;
using Intelibill.Application.Features.Sales.Queries.PreviewSale;
using Intelibill.Application.Features.Sales.Queries.PreviewSaleReturn;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Serilog.Events;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Controllers;

public sealed partial class SalesControllerTests
{
    [Fact]
    public async Task SearchSellables_WhenBarcodeProvided_UsesBarcodeMode()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var barcode = $"QR|01|{Guid.NewGuid():N}|TRACE|{Guid.NewGuid():N}|PAYLOAD|{new string('B', 24)}";
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var sellables = CreateSellables();
        _bus.InvokeAsync<ErrorOr<IReadOnlyList<SellableDto>>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<IReadOnlyList<SellableDto>>>(sellables.ToList()));

        var result = await _controller.SearchSellables(null, barcode, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(sellables, ok.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<IReadOnlyList<SellableDto>>>(
            Arg.Is<SearchSellablesQuery>(q =>
                q.UserId == userId
                && q.ShopId == shopId
                && q.SearchTerm == barcode
                && q.IsBarcodeLookup),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SearchSellables_WhenSearchTermAndBarcodeProvided_PrioritizesSearchMode()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var searchTerm = "apple";
        var barcode = $"QR|01|{Guid.NewGuid():N}|TRACE|{Guid.NewGuid():N}|PAYLOAD|{new string('B', 24)}";
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var sellables = CreateSellables();
        _bus.InvokeAsync<ErrorOr<IReadOnlyList<SellableDto>>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<IReadOnlyList<SellableDto>>>(sellables.ToList()));

        var result = await _controller.SearchSellables(searchTerm, barcode, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(sellables, ok.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<IReadOnlyList<SellableDto>>>(
            Arg.Is<SearchSellablesQuery>(q =>
                q.UserId == userId
                && q.ShopId == shopId
                && q.SearchTerm == searchTerm
                && !q.IsBarcodeLookup),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SearchSellables_WhenSearchTermMissing_ReturnsBadRequest()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var result = await _controller.SearchSellables("   ", null, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        await _bus.DidNotReceive().InvokeAsync<ErrorOr<IReadOnlyList<SellableDto>>>(
            Arg.Any<object>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetSaleDetail_WhenUserMissing_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.GetSaleDetail(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task GetSaleDetail_WhenSuccessful_ReturnsOk()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var sale = new SaleDto(
            saleId,
            "INV-001",
            null,
            "Ravi Kumar",
            "+919876543210",
            PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            500m,
            0m,
            500m,
            0m,
            500m,
            90m,
            0m,
            [],
            []);
        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SaleDto>>(sale));

        var result = await _controller.GetSaleDetail(saleId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(sale, ok.Value);
    }

    [Fact]
    public async Task GetSaleByReturnNumber_WhenSuccessful_ReturnsOriginalSaleDetail()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var sale = new SaleDto(
            saleId,
            "INV-001",
            null,
            "Ravi Kumar",
            "+919876543210",
            PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            500m,
            0m,
            500m,
            0m,
            500m,
            90m,
            0m,
            [],
            []);
        _bus.InvokeAsync<ErrorOr<Guid>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Guid>>(saleId));
        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SaleDto>>(sale));

        var result = await _controller.GetSaleByReturnNumber("RET-001", CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(sale, ok.Value);
        await _bus.Received(1).InvokeAsync<ErrorOr<Guid>>(
            Arg.Is<GetSaleByReturnNumberQuery>(q =>
                q.UserId == userId
                && q.ShopId == shopId
                && q.ReturnNumber == "RET-001"),
            Arg.Any<CancellationToken>());
        await _bus.Received(1).InvokeAsync<ErrorOr<SaleDto>>(
            Arg.Is<GetSaleDetailQuery>(q =>
                q.UserId == userId
                && q.ShopId == shopId
                && q.SaleId == saleId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PreviewSaleReturn_WhenUserMissing_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.PreviewSaleReturn(
            Guid.NewGuid(),
            new PreviewSaleReturnRequest(null, null, []),
            CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task PreviewSaleReturn_WhenActiveShopMissing_ReturnsBadRequest()
    {
        SetUserClaims(new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()));

        var result = await _controller.PreviewSaleReturn(
            Guid.NewGuid(),
            new PreviewSaleReturnRequest(null, null, []),
            CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task PreviewSaleReturn_WhenSuccessful_ReturnsOkAndDispatchesQuery()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var saleItemId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var dto = new SaleReturnPreviewDto(
            saleId,
            HasFinancialAccess: true,
            [],
            new SaleReturnPreviewFinancialDto(100m, 25m, 75m, 90m, 10m, 25m, 0m),
            []);
        _bus.InvokeAsync<ErrorOr<SaleReturnPreviewDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SaleReturnPreviewDto>>(dto));

        var result = await _controller.PreviewSaleReturn(
            saleId,
            new PreviewSaleReturnRequest(
                DueReductionOverrideAmount: 25m,
                DueOverrideReason: "Customer request",
                [new PreviewSaleReturnItemRequest(saleItemId, 1m, SaleReturnCondition.Restockable, 100m, "Sealed")]),
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(dto, ok.Value);
        await _bus.Received(1).InvokeAsync<ErrorOr<SaleReturnPreviewDto>>(
            Arg.Is<PreviewSaleReturnQuery>(q =>
                q.ActorUserId == userId
                && q.ShopId == shopId
                && q.SaleId == saleId
                && q.DueReductionOverrideAmount == 25m
                && q.Items.Count == 1
                && q.Items[0].SaleItemId == saleItemId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PreviewSale_WhenSuccessful_ReturnsOkAndDispatchesQuery()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var dto = new SalePreviewDto(
            TotalAmount: 100m,
            TotalTaxableAmount: 90m,
            TotalTaxAmount: 10m,
            TotalDiscountAmount: 0m,
            SaleLevelEligibleSubtotal: 90m,
            ConfiguredSaleRule: null,
            Lines: [],
            Infos: [],
            Warnings: []);

        _bus.InvokeAsync<ErrorOr<SalePreviewDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SalePreviewDto>>(dto));

        var request = new PreviewSaleRequest(
            new InstantDiscountRequest(InstantDiscountType.None, 0m),
            [
                new PreviewSaleItemRequest(
                    batchId,
                    "BC-001",
                    "B-01",
                    "Rice",
                    1m,
                    80m,
                    100m,
                    120m,
                    18m,
                    false,
                    new InstantDiscountRequest(InstantDiscountType.None, 0m),
                    "line-1"),
            ]);

        var result = await _controller.PreviewSale(request, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(dto, ok.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<SalePreviewDto>>(
            Arg.Is<PreviewSaleQuery>(q =>
                q.ActorUserId == userId
                && q.ShopId == shopId
                && q.SaleDiscount.Type == InstantDiscountType.None
                && q.Items.Count == 1
                && q.Items[0].InventoryBatchId == batchId
                && q.Items[0].ClientLineKey == "line-1"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordSaleReturn_WhenUserMissing_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.RecordSaleReturn(
            Guid.NewGuid(),
            new RecordSaleReturnRequest(ReturnPayoutDestination.Refund, null, null, null, []),
            CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task RecordSaleReturn_WhenSuccessful_ReturnsRefreshedSaleDetail()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var saleItemId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var sale = new SaleDto(
            saleId,
            "INV-001",
            null,
            "Ravi Kumar",
            "+919876543210",
            PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            500m,
            0m,
            500m,
            0m,
            500m,
            45m,
            0m,
            [],
            [])
        {
            Returns = [
                new SaleReturnDto(
                    Guid.NewGuid(),
                    "RET-20260505-ABC123EF",
                    DateTimeOffset.UtcNow,
                    userId,
                    null,
                    100m,
                    0m,
                    100m,
                    ReturnPayoutDestination.Refund,
                    90m,
                    10m,
                    null,
                    [])
            ],
        };

        _bus.InvokeAsync<ErrorOr<Success>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Success>>(Result.Success));
        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SaleDto>>(sale));

        var result = await _controller.RecordSaleReturn(
            saleId,
            new RecordSaleReturnRequest(
                ReturnPayoutDestination.Refund,
                DueReductionOverrideAmount: null,
                DueOverrideReason: null,
                Notes: "Customer returned sealed item",
                [new RecordSaleReturnItemRequest(saleItemId, 1m, SaleReturnCondition.Restockable, 100m, "Sealed")]),
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(sale, ok.Value);
        await _bus.Received(1).InvokeAsync<ErrorOr<Success>>(
            Arg.Is<RecordSaleReturnCommand>(c =>
                c.ActorUserId == userId
                && c.ShopId == shopId
                && c.SaleId == saleId
                && c.PayoutDestination == ReturnPayoutDestination.Refund
                && c.Items.Count == 1
                && c.Items[0].SaleItemId == saleItemId),
            Arg.Any<CancellationToken>());
        await _bus.Received(1).InvokeAsync<ErrorOr<SaleDto>>(
            Arg.Is<GetSaleDetailQuery>(q =>
                q.UserId == userId
                && q.ShopId == shopId
                && q.SaleId == saleId),
            Arg.Any<CancellationToken>());
    }
#pragma warning restore CA1506

    [Fact]
    public async Task VoidSaleReturn_WhenSuccessful_ReturnsNoContentAndDispatchesCommand()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var saleReturnId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        _bus.InvokeAsync<ErrorOr<Success>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Success>>(Result.Success));

        var result = await _controller.VoidSaleReturn(
            saleReturnId,
            new VoidSaleReturnRequest("Duplicate return"),
            CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        await _bus.Received(1).InvokeAsync<ErrorOr<Success>>(
            Arg.Is<VoidSaleReturnCommand>(c =>
                c.ActorUserId == userId
                && c.ShopId == shopId
                && c.SaleReturnId == saleReturnId
                && c.Reason == "Duplicate return"),
            Arg.Any<CancellationToken>());
    }
}
