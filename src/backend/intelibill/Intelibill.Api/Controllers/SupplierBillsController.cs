using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.SupplierBills;
using Intelibill.Application.Features.SupplierBills.Commands;
using Intelibill.Application.Features.SupplierBills.Queries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/supplier-bills")]
[Authorize(Policy = "OwnerOrManager")]
public sealed class SupplierBillsController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpPost]
    [LicenceAction(LicenceAction.NewTrading)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> Record(SupplierBillRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var command = new RecordSupplierBillCommand(UserId!.Value, ActiveShopId!.Value, request, SessionClaims.TryRead(User));
        var result = await Bus.InvokeAsync<ErrorOr<SupplierBillResultDto>>(command, ct);
        return result.ToActionResult(Ok);
    }

    [HttpPost("preview")]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> Preview(SupplierBillRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var query = new PreviewSupplierBillQuery(UserId!.Value, ActiveShopId!.Value, request);
        var result = await Bus.InvokeAsync<ErrorOr<SupplierBillDto>>(query, ct);
        return result.ToActionResult(Ok);
    }

    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> List([FromQuery] SupplierBillListRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var query = new GetSupplierBillsQuery(UserId!.Value, ActiveShopId!.Value, request);
        var result = await Bus.InvokeAsync<ErrorOr<SupplierBillPageDto>>(query, ct);
        return result.ToActionResult(Ok);
    }

    [HttpGet("{id:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var query = new GetSupplierBillDetailQuery(UserId!.Value, ActiveShopId!.Value, id);
        var result = await Bus.InvokeAsync<ErrorOr<SupplierBillDto>>(query, ct);
        return result.ToActionResult(Ok);
    }

    [HttpPost("{id:guid}/void")]
    [Authorize(Policy = "OwnerOnly")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> Void(Guid id, SupplierBillVoidRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var command = new VoidSupplierBillCommand(UserId!.Value, ActiveShopId!.Value, id, request, SessionClaims.TryRead(User));
        var result = await Bus.InvokeAsync<ErrorOr<SupplierBillResultDto>>(command, ct);
        return result.ToActionResult(Ok);
    }

    [HttpGet("unbilled-lots")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetUnbilledLots(
        [FromQuery] Guid supplierId,
        [FromQuery] Guid? purchaseOrderId,
        [FromQuery] Guid? purchaseOrderReceiptId,
        CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var query = new GetUnbilledReceiptLotsQuery(
            UserId!.Value, ActiveShopId!.Value, supplierId, purchaseOrderId, purchaseOrderReceiptId);
        var result = await Bus.InvokeAsync<ErrorOr<UnbilledLotPage>>(query, ct);
        return result.ToActionResult(page => Ok(page.Items));
    }

#pragma warning disable IB1004 // Preserve action parameter names and binding sources.
    [HttpGet("unbilled-lots/page")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetUnbilledLotPage(
        [FromQuery] Guid supplierId,
        [FromQuery] Guid? purchaseOrderId,
        [FromQuery] Guid? purchaseOrderReceiptId,
        [FromQuery] string? receiptValueIds,
        [FromQuery] Guid? cursor,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
#pragma warning restore IB1004
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var query = new GetUnbilledReceiptLotsQuery(
            UserId!.Value, ActiveShopId!.Value, supplierId, purchaseOrderId, purchaseOrderReceiptId, receiptValueIds, cursor, pageSize);
        var result = await Bus.InvokeAsync<ErrorOr<UnbilledLotPage>>(query, ct);
        return result.ToActionResult(Ok);
    }
}
