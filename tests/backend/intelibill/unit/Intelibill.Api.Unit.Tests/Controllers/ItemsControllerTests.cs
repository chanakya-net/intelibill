using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using ErrorOr;
using Intelibill.Api.Controllers;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Items.Commands.AddItem;
using Intelibill.Application.Features.Items.Barcodes.GenerateItemBarcode;
using Intelibill.Application.Features.Items.Barcodes.PrintBarcodeLabels;
using Intelibill.Application.Features.Items.Commands.UpdateItem;
using Intelibill.Application.Features.Items.DTOs;
using Intelibill.Application.Features.Items.Barcodes;
using Intelibill.Application.Features.Items.Queries.GetProductDetails;
using Intelibill.Application.Features.Items.Queries.GetItems;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Controllers;

public partial class ItemsControllerTests
{
    private readonly IMessageBus _bus = Substitute.For<IMessageBus>();
    private readonly IItemCatalogStreamingService _itemCatalogStreamingService = Substitute.For<IItemCatalogStreamingService>();
    private readonly ItemsController _controller;

    public ItemsControllerTests()
    {
        _controller = new ItemsController(_bus, _itemCatalogStreamingService);
    }

    [Fact]
    public async Task GetItems_WhenNoUserClaim_ReturnsUnauthorized()
    {
        SetUserClaims();

        var result = await _controller.GetItems(null, null, cancellationToken: CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task GetItems_WhenValid_ReturnsOk()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var resultDto = new ItemCatalogResultDto(
            Items:
            [
                new ItemDto(Guid.NewGuid(), "Milk", "B001", null, "ltr", true, 10m, 42m, 420m, 12m, "reorder", "0401", 5m, false, null, 0),
            ],
            TotalCount: 1,
            PageNumber: 1,
            PageSize: 20,
            Summary: new ItemCatalogSummaryDto(1, 1, 0, 1, 0, 420m));

        _bus.InvokeAsync<ErrorOr<ItemCatalogResultDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<ItemCatalogResultDto>>(resultDto));

        var result = await _controller.GetItems(
            search: "milk",
            status: "active",
            pageNumber: 1,
            pageSize: 20,
            cancellationToken: CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(resultDto, ok.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<ItemCatalogResultDto>>(
            Arg.Is<GetItemsQuery>(q =>
                q.UserId == userId
                && q.ActiveShopId == shopId
                && q.Search == "milk"
                && q.Status == "active"
                && q.PageNumber == 1
                && q.PageSize == 20),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetProductDetails_WhenValid_ForwardsAuthorizationHeader()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        SetUserClaims(
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("active_shop_id", shopId.ToString()));

        var barcode = CreateQrLikeBarcode();
        _controller.HttpContext.Request.Headers.Authorization = "Bearer token-123";

        var dto = new ProductDetailsDto(
            Name: "Rice",
            Description: "Premium",
            Uom: "kg",
            CostPrice: 80m,
            Mrp: 100m,
            SalesPrice: 95m,
            SupplierId: null,
            SupplierName: null,
            TaxIncluded: null,
            TaxRatePercent: null,
            HsnCode: null);

        _bus.InvokeAsync<ErrorOr<ProductDetailsDto>>(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(dto);

        var result = await _controller.GetProductDetails(name: null, barcode: barcode, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(dto, ok.Value);

        await _bus.Received(1).InvokeAsync<ErrorOr<ProductDetailsDto>>(
            Arg.Is<GetProductDetailsByNameOrBarcodeQuery>(q =>
                q.UserId == userId
                && q.ActiveShopId == shopId
                && q.ProductName == null
                && q.Barcode == barcode
                && q.AuthorizationHeader == "Bearer token-123"),
            Arg.Any<CancellationToken>());
    }
}
