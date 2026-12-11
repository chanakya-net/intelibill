using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Application.Features.PurchaseOrders.Commands.CancelPurchaseOrder;
using Intelibill.Application.Features.PurchaseOrders.Commands.ClosePurchaseOrder;
using Intelibill.Application.Features.PurchaseOrders.Commands.CreatePurchaseOrderDraft;
using Intelibill.Application.Features.PurchaseOrders.Commands.DeletePurchaseOrderDraft;
using Intelibill.Application.Features.PurchaseOrders.Commands.PlacePurchaseOrder;
using Intelibill.Application.Features.PurchaseOrders.Commands.ReceivePurchaseOrder;
using Intelibill.Application.Features.PurchaseOrders.Commands.UpdatePurchaseOrderDraft;
using Intelibill.Application.Features.PurchaseOrders.DTOs;
using Intelibill.Application.Features.PurchaseOrders.Queries.GetPurchaseOrderDetail;
using Intelibill.Application.Features.PurchaseOrders.Queries.GetPurchaseOrders;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/purchase-orders")]
[Authorize]
public sealed class PurchaseOrdersController : AuthenticatedControllerBase
{
    public PurchaseOrdersController(IMessageBus bus) : base(bus)
    {
    }

#pragma warning disable IB1004 // Preserve action parameter names and binding sources.
    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetPurchaseOrders(
        [FromQuery] string? search = null,
        [FromQuery] PurchaseOrderStatus? status = null,
        [FromQuery(Name = "order_date_from")] DateOnly? orderDateFrom = null,
        [FromQuery(Name = "order_date_to")] DateOnly? orderDateTo = null,
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 20,
        CancellationToken cancellationToken = default)
#pragma warning restore IB1004
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderPagedResultDto>>(
            new GetPurchaseOrdersQuery(
                UserId!.Value,
                ActiveShopId!.Value,
                search,
                status,
                orderDateFrom,
                orderDateTo,
                page,
                pageSize,
                SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("{purchaseOrderId:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetPurchaseOrderDetail(
        Guid purchaseOrderId,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderDetailDto>>(
            new GetPurchaseOrderDetailQuery(UserId!.Value, ActiveShopId!.Value, purchaseOrderId, SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> CreatePurchaseOrderDraft(
        [FromBody] CreatePurchaseOrderDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderDetailDto>>(
            new CreatePurchaseOrderDraftCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                request.SupplierId,
                request.OrderDate,
                request.ExpectedDeliveryDate,
                request.SupplierReferenceNumber,
                request.Notes,
                request.SupplierName,
                request.SupplierReference,
                request.Lines.Select(l => new CreatePurchaseOrderLineInput(
                    l.ItemId, l.Description, l.ExpectedQuantity, l.UnitCost)).ToList(),
                SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(po => CreatedAtAction(
            nameof(GetPurchaseOrderDetail),
            new { purchaseOrderId = po.PurchaseOrderId },
            po));
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPut("{purchaseOrderId:guid}")]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> UpdatePurchaseOrderDraft(
        Guid purchaseOrderId,
        [FromBody] UpdatePurchaseOrderDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderDetailDto>>(
            new UpdatePurchaseOrderDraftCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                purchaseOrderId,
                request.SupplierId,
                request.OrderDate,
                request.ExpectedDeliveryDate,
                request.SupplierReferenceNumber,
                request.Notes,
                request.Lines.Select(l => new UpdatePurchaseOrderLineInput(
                    l.ItemId, l.Description, l.ExpectedQuantity, l.UnitCost)).ToList(),
                SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpPost("{purchaseOrderId:guid}/place")]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> PlacePurchaseOrder(
        Guid purchaseOrderId,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderDetailDto>>(
            new PlacePurchaseOrderCommand(UserId!.Value, ActiveShopId!.Value, purchaseOrderId, SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpDelete("{purchaseOrderId:guid}")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> DeletePurchaseOrderDraft(
        Guid purchaseOrderId,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<Deleted>>(
            new DeletePurchaseOrderDraftCommand(UserId!.Value, ActiveShopId!.Value, purchaseOrderId, SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(_ => NoContent());
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{purchaseOrderId:guid}/cancel")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> CancelPurchaseOrder(
        Guid purchaseOrderId,
        [FromBody] CancelPurchaseOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderDetailDto>>(
            new CancelPurchaseOrderCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                purchaseOrderId,
                request.Reason,
                SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{purchaseOrderId:guid}/close")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> ClosePurchaseOrder(
        Guid purchaseOrderId,
        [FromBody] ClosePurchaseOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderDetailDto>>(
            new ClosePurchaseOrderCommand(UserId!.Value, ActiveShopId!.Value, purchaseOrderId, request.Reason, SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpPost("{purchaseOrderId:guid}/receipts")]
    [SuspensionAtSource(CheckRecovery = true)]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> ReceivePurchaseOrder(
        Guid purchaseOrderId,
        [FromBody] ReceivePurchaseOrderRequest? request,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var lines = request?.Lines ?? [];

        var result = await Bus.InvokeAsync<ErrorOr<PurchaseOrderDetailDto>>(
            new ReceivePurchaseOrderCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                purchaseOrderId,
                request?.ReferenceNumber,
                request?.Notes,
                request?.ReceivedAt,
                lines.Select(l => new ReceivePurchaseOrderLineInput(
                    l.PurchaseOrderLineId,
                    l.Barcode,
                    l.BatchNumber,
                    l.Quantity,
                    l.TotalPurchaseCost,
                    l.Mrp,
                    l.SalesPrice,
                    l.TaxRatePercent,
                    l.TaxIncluded,
                    l.PurchaseTaxIncluded,
                    l.ExpiryDate,
                    l.ManufacturingDate,
                    l.ClientLineId)).ToList(),
                request?.OperationId,
                SessionClaims.TryRead(User)),
            cancellationToken);

        if (!result.IsError)
        {
            return Ok(result.Value);
        }

        var problem = (ObjectResult)result.Errors.ToProblemResult();
        if (problem.Value is ProblemDetails details)
        {
            details.Extensions["rowErrors"] = result.Errors.Select(error =>
            {
                var row = new Dictionary<string, object> { ["code"] = error.Code, ["description"] = error.Description };
                if (error.Metadata is not null)
                {
                    if (error.Metadata.TryGetValue("clientLineId", out var id) && id is Guid clientId)
                    {
                        row["clientLineId"] = clientId;
                    }

                    if (error.Metadata.TryGetValue("lineIndex", out var index) && index is int lineIndex)
                    {
                        row["lineIndex"] = lineIndex;
                    }

                    if (error.Metadata.TryGetValue("field", out var field) && field is string fieldName)
                    {
                        row["field"] = fieldName;
                    }
                }
                return row;
            }).ToList();
        }
        return problem;
    }
}

public sealed record CreatePurchaseOrderDraftLineRequest(
    Guid ItemId,
    string Description,
    int ExpectedQuantity,
    decimal UnitCost);

public sealed record CreatePurchaseOrderDraftRequest(
    Guid? SupplierId,
    DateOnly? OrderDate,
    DateOnly? ExpectedDeliveryDate,
    string? SupplierReferenceNumber,
    string? Notes,
    string? SupplierName,
    string? SupplierReference,
    IReadOnlyList<CreatePurchaseOrderDraftLineRequest> Lines);

public sealed record UpdatePurchaseOrderDraftLineRequest(
    Guid ItemId,
    string Description,
    int ExpectedQuantity,
    decimal UnitCost);

public sealed record UpdatePurchaseOrderDraftRequest(
    Guid? SupplierId,
    DateOnly? OrderDate,
    DateOnly? ExpectedDeliveryDate,
    string? SupplierReferenceNumber,
    string? Notes,
    IReadOnlyList<UpdatePurchaseOrderDraftLineRequest> Lines);

public sealed record CancelPurchaseOrderRequest(string? Reason);

public sealed record ClosePurchaseOrderRequest(string? Reason);

public sealed record ReceivePurchaseOrderLineRequest(
    Guid PurchaseOrderLineId,
    string Barcode,
    string BatchNumber,
    int Quantity,
    decimal TotalPurchaseCost,
    decimal Mrp,
    decimal SalesPrice,
    decimal TaxRatePercent,
    bool TaxIncluded,
    bool PurchaseTaxIncluded,
    DateOnly? ExpiryDate,
    DateOnly? ManufacturingDate,
    Guid? ClientLineId = null);

public sealed record ReceivePurchaseOrderRequest(
    string? ReferenceNumber,
    string? Notes,
    DateTimeOffset? ReceivedAt,
    IReadOnlyList<ReceivePurchaseOrderLineRequest> Lines,
    Guid? OperationId = null);
