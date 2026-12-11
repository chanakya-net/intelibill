using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Application.Features.Inventory.Commands.AddInventory;
using Intelibill.Application.Features.Inventory.Commands.AddInventoryBatch;
using Intelibill.Application.Features.Inventory.DTOs;
using Intelibill.Application.Features.Inventory.Queries.GetInventoryBatches;
using Intelibill.Application.Features.Inventory.Queries.GetAdjustmentHistory;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/inventory")]
[Authorize]
public sealed partial class InventoryController : AuthenticatedControllerBase
{
    public InventoryController(IMessageBus bus) : base(bus)
    {
    }

    [HttpGet("batches")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetInventoryBatches(CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PaginatedList<InventoryBatchDto>>>(
            new GetInventoryBatchesQuery(UserId!.Value, ActiveShopId!.Value),
            cancellationToken);

        return result.ToActionResult(page => Ok(page.Items));
    }

#pragma warning disable IB1004 // Preserve action parameter names and binding sources.
    [HttpGet("batches/page")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetInventoryBatchPage(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] BatchDirectoryStatus status = BatchDirectoryStatus.All,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] Guid? batchId = null,
        CancellationToken cancellationToken = default)
#pragma warning restore IB1004
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        bool? isVoided = status switch
        {
            BatchDirectoryStatus.Active => false,
            BatchDirectoryStatus.Voided => true,
            _ => null,
        };
        var request = new BatchDirectoryRequest(pageNumber, pageSize, search, isVoided, from, to, batchId);
        var result = await Bus.InvokeAsync<ErrorOr<PaginatedList<InventoryBatchDto>>>(
            new GetInventoryBatchesQuery(UserId!.Value, ActiveShopId!.Value, request),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable IB1004 // Preserve action parameter names and binding sources.
    [HttpGet("adjustments")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetAdjustmentHistory(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] Guid? itemId = null,
        [FromQuery] Guid? batchId = null,
        [FromQuery] InventoryAdjustmentDirection? direction = null,
        [FromQuery] InventoryAdjustmentReason? reason = null,
        [FromQuery(Name = "from")] DateTimeOffset? from = null,
        [FromQuery(Name = "to")] DateTimeOffset? to = null,
        [FromQuery] bool includeVoided = false,
        CancellationToken cancellationToken = default)
#pragma warning restore IB1004
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<PaginatedList<InventoryAdjustmentHistoryDto>>>(
            new GetAdjustmentHistoryQuery(
                UserId!.Value,
                ActiveShopId!.Value,
                pageNumber,
                pageSize,
                itemId,
                batchId,
                direction,
                reason,
                from,
                to,
                includeVoided),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("inbound")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> AddInventory([FromBody] AddInventoryRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<AddInventoryResultDto>>(
            new AddInventoryCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                request.ItemName,
                request.Barcode,
                request.ItemDescription,
                request.HsnCode,
                request.Uom,
                request.BatchNumber,
                request.Quantity,
                request.TotalPurchaseCost,
                request.Mrp,
                request.SalesPrice,
                request.TaxRatePercent,
                request.TaxIncluded,
                request.PurchaseTaxIncluded,
                request.ExpiryDate,
                request.ManufacturingDate,
                request.SupplierId,
                request.ReferenceNumber,
                request.Notes,
                request.PerformedAt,
                SessionClaims.TryRead(User)),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("inbound/batch")]
    [SuspensionAtSource(CheckRecovery = true)]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> AddInventoryBatch([FromBody] AddInventoryBatchRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (request.Items.Count == 0)
        {
            return new List<Error>
            {
                Errors.Inventory.BatchEmpty
            }.ToProblemResult();
        }

        if (request.Items.Count > 100)
        {
            return new List<Error>
            {
                Errors.Inventory.BatchLimitExceeded
            }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<AddInventoryBatchResultDto>>(
            new AddInventoryBatchCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                request.Items.Select(
                    row => new AddInventoryBatchRowCommand(
                        row.ClientRowId,
                        row.ItemName,
                        row.Barcode,
                        row.ItemDescription,
                        row.Uom,
                        row.BatchNumber,
                        row.Quantity,
                        row.TotalPurchaseCost,
                        row.Mrp,
                        row.SalesPrice,
                        row.TaxRatePercent,
                        row.TaxIncluded,
                        row.PurchaseTaxIncluded,
                        row.ExpiryDate,
                        row.ManufacturingDate,
                        row.SupplierId,
                        row.ReferenceNumber,
                        row.Notes,
                        row.PerformedAt,
                        row.HsnCode))
                    .ToArray(),
                request.OperationKey ?? string.Empty,
                SessionClaims.TryRead(User)),
            cancellationToken);

        if (result.IsError)
        {
            return result.Errors.ToList().ToProblemResult();
        }

        var response = ToBatchResponse(result.Value);

        if (result.Value.FailedCount > 0)
        {
            return new ObjectResult(response) { StatusCode = 207 };
        }

        return Ok(response);
    }
#pragma warning restore CA1062

    private static AddInventoryBatchResponse ToBatchResponse(AddInventoryBatchResultDto batch) =>
        new AddInventoryBatchResponse(
            batch.RequestedCount,
            batch.SuccessCount,
            batch.FailedCount,
            batch.Succeeded
                .Select(row => new AddInventoryBatchSucceededRow(row.ClientRowId, row.Result))
                .ToArray(),
            batch.Failed
                .Select(
                    row => new AddInventoryBatchFailedRow(
                        row.ClientRowId,
                        row.ItemName,
                        row.Barcode,
                        row.Errors.Select(error => new AddInventoryBatchRowError(error.Code, error.Description)).ToArray(),
                        row.Retryable))
                .ToArray());
}

public enum BatchDirectoryStatus
{
    All,
    Active,
    Voided,
}
