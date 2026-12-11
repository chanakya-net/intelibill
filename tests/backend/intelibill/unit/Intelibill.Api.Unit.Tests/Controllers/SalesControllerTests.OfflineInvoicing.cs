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
    public async Task RecordSale_WhenNoUserClaim_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.RecordSale(CreateRequest(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task SyncOfflineSales_WhenNoUserClaim_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.SyncOfflineSales(CreateOfflineSyncRequest(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task ReserveInvoiceLease_WhenNoUserClaim_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.ReserveInvoiceLease(new ReserveInvoiceLeaseRequest("device-1"), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task ReserveInvoiceLease_WhenNoActiveShopClaim_ReturnsBadRequest()
    {
        SetUserClaims(new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()));

        var result = await _controller.ReserveInvoiceLease(new ReserveInvoiceLeaseRequest("device-1"), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task ReserveInvoiceLease_WhenSessionClaimsMissing_ReturnsUnauthorized()
    {
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()),
            new Claim("active_shop_id", Guid.NewGuid().ToString()));

        var result = await _controller.ReserveInvoiceLease(new ReserveInvoiceLeaseRequest("device-1", 200), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
        await _bus.DidNotReceive().InvokeAsync<ErrorOr<InvoiceLeaseDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReserveInvoiceLease_WhenValid_ReturnsOkAndDispatchesCommand()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        SetScopedSession(userId, shopId, sessionId);

        var dto = CreateLeaseDto(shopId, "device-1");
        _bus.InvokeAsync<ErrorOr<InvoiceLeaseDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(dto);

        var result = await _controller.ReserveInvoiceLease(new ReserveInvoiceLeaseRequest("device-1", 200), CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(dto, ok.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<InvoiceLeaseDto>>(
            Arg.Is<ReserveInvoiceLeaseCommand>(c =>
                c.ActorUserId == userId
                && c.ShopId == shopId
                && c.DeviceId == "device-1"
                && c.BlockSize == 200
                && c.SessionId == sessionId
                && c.Session != null
                && c.Session.SessionId == sessionId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordSale_WhenNoActiveShopClaim_ReturnsBadRequest()
    {
        SetUserClaims(new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()));

        var result = await _controller.RecordSale(CreateRequest(), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task SyncOfflineSales_WhenNoActiveShopClaim_ReturnsBadRequest()
    {
        SetUserClaims(new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()));

        var result = await _controller.SyncOfflineSales(CreateOfflineSyncRequest(), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task RecordSale_WhenValid_ReturnsCreated()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        SetScopedSession(userId, shopId, sessionId);

        var request = CreateRequest(batchId);
        var dto = CreateDto();
        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(dto);

        var result = await _controller.RecordSale(request, CancellationToken.None);

        var createdResult = Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(StatusCodes.Status201Created, createdResult.StatusCode);
        Assert.Equal(dto, createdResult.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<SaleDto>>(
            Arg.Is<RecordSaleCommand>(c =>
                c.ActorUserId == userId
                && c.Session.SessionId == sessionId
                && c.ShopId == shopId
                && !string.IsNullOrWhiteSpace(c.IdempotencyKey)
                && c.PaymentMethod == PaymentMethod.Cash
                && c.PaidAmount == 500m
                && c.DueAmount == 0m
                && c.Items.Count == 1
                && c.Items[0].Barcode == "BC-001"
                && c.Items[0].InventoryBatchId == batchId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordSale_WhenCreditNoteRedemptionProvided_UsesRedemptionTotal()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        SetScopedSession(userId, shopId, Guid.NewGuid());

        var request = CreateRequest(
            batchId,
            [new CreditNoteRedemptionRequest("CN-001", 10m)]) with
        {
            CreditNoteAppliedAmount = 50m,
        };
        var dto = CreateDto();
        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(dto);

        var result = await _controller.RecordSale(request, CancellationToken.None);

        var createdResult = Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(dto, createdResult.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<SaleDto>>(
            Arg.Is<RecordSaleCommand>(c =>
                c.CreditNoteAppliedAmount == 10m
                && c.CreditNoteRedemptions!.Count == 1
                && c.CreditNoteRedemptions[0].Code == "CN-001"
                && c.CreditNoteRedemptions[0].Amount == 10m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordSale_WhenCreditNoteCustomerMismatchConfirmed_MapsFlag()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetScopedSession(userId, shopId, Guid.NewGuid());

        var request = CreateRequest(
            creditNoteRedemptions: [new CreditNoteRedemptionRequest("CN-001", 10m)],
            creditNoteCustomerMismatchConfirmed: true);
        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(CreateDto());

        await _controller.RecordSale(request, CancellationToken.None);

        await _bus.Received(1).InvokeAsync<ErrorOr<SaleDto>>(
            Arg.Is<RecordSaleCommand>(c => c.CreditNoteCustomerMismatchConfirmed),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncOfflineSales_WhenValid_ReturnsOkAndDispatchesCommand()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var request = CreateOfflineSyncRequest(batchId);
        var response = new OfflineSalesSyncResponseDto(
            [new OfflineSaleSyncResultDto(
                request.Sales[0].ClientSaleId,
                "created",
                Guid.NewGuid(),
                request.Sales[0].InvoiceNumber,
                [])]);

        _bus.InvokeAsync<ErrorOr<OfflineSalesSyncResponseDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(response);

        var result = await _controller.SyncOfflineSales(request, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(response, ok.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<OfflineSalesSyncResponseDto>>(
            Arg.Is<SyncOfflineSalesCommand>(c =>
                c.ActorUserId == userId
                && c.ShopId == shopId
                && c.DeviceId == request.DeviceId
                && c.Sales.Count == 1
                && c.Sales[0].InvoiceNumber == request.Sales[0].InvoiceNumber
                && c.Sales[0].Items[0].InventoryBatchId == batchId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncOfflineSales_WhenRequestBodyMissing_ReturnsBadRequest()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var result = await _controller.SyncOfflineSales(null, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        await _bus.DidNotReceive().InvokeAsync<ErrorOr<OfflineSalesSyncResponseDto>>(
            Arg.Any<object>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncOfflineSales_WhenSalesMissing_ReturnsBadRequest()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));
        var request = CreateOfflineSyncRequest() with { Sales = null! };

        var result = await _controller.SyncOfflineSales(request, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        await _bus.DidNotReceive().InvokeAsync<ErrorOr<OfflineSalesSyncResponseDto>>(
            Arg.Any<object>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordSale_WhenItemNotFound_ReturnsNotFound()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetScopedSession(userId, shopId, Guid.NewGuid());

        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Errors.Sale.ItemNotFound("BC-999"));

        var result = await _controller.RecordSale(CreateRequest(), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
    }

    [Fact]
    public async Task RecordSale_WhenInsufficientStock_ReturnsBadRequest()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetScopedSession(userId, shopId, Guid.NewGuid());

        _bus.InvokeAsync<ErrorOr<SaleDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Errors.Sale.InsufficientStock("BC-001", "B-01"));

        var result = await _controller.RecordSale(CreateRequest(), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetSales_WhenUserMissing_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.GetSales(cancellationToken: CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task GetSales_WhenActiveShopMissing_ReturnsProblemResult()
    {
        var userId = Guid.NewGuid();
        SetUserClaims(new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()));

        var result = await _controller.GetSales(cancellationToken: CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetSales_WhenSuccessful_ReturnsOk()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        IReadOnlyList<SaleListItemDto> sales = [];
        var response = new SalesHistoryResultDto(
            Items: sales,
            TotalCount: 0,
            PageNumber: 1,
            PageSize: 20,
            Summary: new SalesHistorySummaryDto(0m, 0, 0m));
        _bus.InvokeAsync<ErrorOr<SalesHistoryResultDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SalesHistoryResultDto>>(response));

        var result = await _controller.GetSales(cancellationToken: CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(response, ok.Value);
    }

    [Fact]
    public async Task SearchSellables_WhenSuccessful_ReturnsOkAndDispatchesQuery()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var searchTerm = "rice";
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var sellables = CreateSellables();
        _bus.InvokeAsync<ErrorOr<IReadOnlyList<SellableDto>>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<IReadOnlyList<SellableDto>>>(sellables.ToList()));

        var result = await _controller.SearchSellables(searchTerm, null, CancellationToken.None);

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
}
