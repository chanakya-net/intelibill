using Intelibill.Application.Common.Licensing;
using Intelibill.Api.Extensions;
using Intelibill.Application.Features.SupplierReturns.DTOs;
using Intelibill.Application.Features.SupplierReturns.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController, Authorize, Route("api/supplier-returns")]
public sealed class SupplierReturnsController(
    IMessageBus bus,
    SupplierReturnService service,
    SupplierReturnHistoryReader history) : AuthenticatedControllerBase(bus)
{
    [HttpPost("preview")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> Preview(SupplierReturnPreviewRequest request, CancellationToken ct)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (await service.PreviewAsync(UserId!.Value, ActiveShopId!.Value, request, ct)).ToActionResult(Ok);
    }
    [HttpPost]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> Record(SupplierReturnRequest request, CancellationToken ct)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (await service.RecordAsync(UserId!.Value, ActiveShopId!.Value, request, ct)).ToActionResult(Ok);
    }
    [HttpGet("{id:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (await service.GetAsync(UserId!.Value, ActiveShopId!.Value, id, ct)).ToActionResult(Ok);
    }
    [HttpGet("{id:guid}/debit-note")]
    [LicenceAction(LicenceAction.History)]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> GetDebitNote(Guid id, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        return (await service.GetDebitNoteAsync(UserId!.Value, ActiveShopId!.Value, id, ct)).ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> List([FromQuery] SupplierReturnHistoryRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (await history.ListAsync(
            UserId!.Value,
            ActiveShopId!.Value,
            request with { Search = null },
            cancellationToken)).ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpGet("page")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> ListPage([FromQuery] SupplierReturnHistoryRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (await history.PageAsync(
            UserId!.Value,
            ActiveShopId!.Value,
            request,
            cancellationToken)).ToActionResult(Ok);
    }

    [HttpPost("{id:guid}/credit")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> Credit(Guid id, SupplierReturnCreditRequest request, CancellationToken ct)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (await service.AcceptAsync(UserId!.Value, ActiveShopId!.Value, id, request, ct)).ToActionResult(Ok);
    }
}
[ApiController, Authorize, Route("api/purchase-receipts")]
public sealed class PurchaseReceiptsController(
    IMessageBus bus,
    SupplierReturnService service,
    PurchaseReceiptReversalService reversalService) : AuthenticatedControllerBase(bus)
{
    [HttpGet("{id:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (await service.GetReceiptAsync(UserId!.Value, ActiveShopId!.Value, id, ct)).ToActionResult(Ok);
    }
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{id:guid}/reversal")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> Reverse(Guid id, ReceiptReversalRequest request, CancellationToken ct)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (
            await reversalService.ReverseAsync(
                UserId!.Value,
                ActiveShopId!.Value,
                id,
                false,
                request.OperationKey,
                request.Reason,
                [new(id, request.ExpectedReceiptVersion, request.ExpectedBatchVersion)],
                ct)).ToActionResult(Ok);
    }
#pragma warning restore CA1062
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("/api/purchase-order-receipts/{id:guid}/reversal")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> ReverseGroup(Guid id, GroupReceiptReversalRequest request, CancellationToken ct)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        return (
            await reversalService.ReverseAsync(
                UserId!.Value,
                ActiveShopId!.Value,
                id,
                true,
                request.OperationKey,
                request.Reason,
                request.Lines,
                ct)).ToActionResult(Ok);
    }
#pragma warning restore CA1062
}
