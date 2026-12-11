using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using System.Text.Json;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Items.Commands.AddItem;
using Intelibill.Application.Features.Items.Commands.UpdateItem;
using Intelibill.Application.Features.Items.Barcodes;
using Intelibill.Application.Features.Items.Barcodes.GenerateItemBarcode;
using Intelibill.Application.Features.Items.Barcodes.PrintBarcodeLabels;
using Intelibill.Application.Features.Items.DTOs;
using Intelibill.Application.Features.Items.Queries.GetItems;
using Intelibill.Application.Features.Items.Queries.GetProductDetails;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/items")]
[Authorize]
public sealed class ItemsController : AuthenticatedControllerBase
{
    private readonly IItemCatalogStreamingService _itemCatalogStreamingService;

    public ItemsController(IMessageBus bus, IItemCatalogStreamingService itemCatalogStreamingService)
        : base(bus)
    {
        _itemCatalogStreamingService = itemCatalogStreamingService;
    }

    [HttpGet("stream")]
    [LicenceAction(LicenceAction.History)]
    public async Task StreamItems(CancellationToken cancellationToken)
    {
        if (UserId is null)
        {
            Response.StatusCode = 401;
            return;
        }

        if (ActiveShopId is null)
        {
            Response.StatusCode = 400;
            return;
        }

        var validation = await _itemCatalogStreamingService.ValidateAccessAsync(
            UserId.Value,
            ActiveShopId.Value,
            cancellationToken);

        if (validation.IsError)
        {
            Response.StatusCode = validation.FirstError.Type == ErrorType.NotFound ? 401 : 403;
            return;
        }

        Response.ContentType = "application/x-ndjson; charset=utf-8";
        Response.Headers.CacheControl = "no-store";

        var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var buffer = new NdjsonResponseBuffer(Response);
        await foreach (var item in _itemCatalogStreamingService.StreamByShopAsync(ActiveShopId.Value, cancellationToken))
        {
            await buffer.WriteAsync(JsonSerializer.Serialize(item, jsonOptions), cancellationToken);
        }

        await buffer.FlushAsync(cancellationToken);
    }

    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetItems(
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] GstCatalogueGap? gstGap = null,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<ItemCatalogResultDto>>(
            new GetItemsQuery(UserId!.Value, ActiveShopId!.Value, search, status, pageNumber, pageSize, gstGap),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("details")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetProductDetails(
        [FromQuery] string? name,
        [FromQuery] string? barcode,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(barcode))
        {
            return BadRequest("Either name or barcode must be provided");
        }

        var session = SessionClaims.TryRead(User);
        if (session is null)
        {
            return Unauthorized();
        }

        var authorizationHeader = HttpContext.Request.Headers.Authorization.ToString();

        var result = await Bus.InvokeAsync<ErrorOr<ProductDetailsDto>>(
            new GetProductDetailsByNameOrBarcodeQuery(session, name, barcode, authorizationHeader),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> AddItem([FromBody] AddItemRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var session = SessionClaims.TryRead(User);
        if (session is null)
        {
            return Unauthorized();
        }

        var result = await Bus.InvokeAsync<ErrorOr<ItemDto>>(
            new AddItemCommand(
                session,
                request.Name,
                request.Barcode,
                request.Description,
                request.Uom,
                request.IsActive,
                request.HsnCode,
                request.DefaultTaxRatePercent,
                request.QuantityScale,
                request.SupplyClass),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpPost("barcodes/generate")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<IActionResult> GenerateItemBarcode(CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<GenerateItemBarcodeResultDto>>(
            new GenerateItemBarcodeCommand(
                UserId!.Value,
                ActiveShopId!.Value, SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("barcodes/labels")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    [NotAuditedRead("Item barcode label print is a non-sensitive operational print, not a data export.")]
    public async Task<IActionResult> PrintBarcodeLabels(
        [FromBody] PrintBarcodeLabelsRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<BarcodeLabelPrintResult>>(
            new PrintBarcodeLabelsCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                request.Items),
            cancellationToken);

        return result.ToActionResult(printResult => File(printResult.Content, printResult.ContentType, printResult.FileName));
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPatch("{itemId:guid}")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<IActionResult> UpdateItem(Guid itemId, [FromBody] UpdateItemRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<Success>>(
            new UpdateItemCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                itemId,
                request.Name,
                request.Barcode,
                request.Description,
                request.Uom,
                request.HsnCode,
                request.DefaultTaxRatePercent,
                SessionClaims.TryRead(User),
                request.IsActive,
                request.QuantityScale,
                request.SupplyClass),
            cancellationToken);

        if (result.IsError)
        {
            return result.Errors.ToList().ToProblemResult();
        }

        return NoContent();
    }
#pragma warning restore CA1062
}

public sealed record AddItemRequest(
    string Name,
    string Barcode,
    string? Description,
    string Uom,
    bool IsActive,
    string? HsnCode,
    decimal DefaultTaxRatePercent,
    int? QuantityScale = null,
    GstSupplyClass SupplyClass = GstSupplyClass.Taxable);

public sealed record UpdateItemRequest(
    string Name,
    string Barcode,
    string? Description,
    string Uom,
    string? HsnCode,
    decimal? DefaultTaxRatePercent,
    bool? IsActive,
    int? QuantityScale = null,
    GstSupplyClass SupplyClass = GstSupplyClass.Taxable);
