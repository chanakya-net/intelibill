using Intelibill.Application.Features.Inventory.DTOs;

namespace Intelibill.Application.Features.Inventory.Services;

public static class InboundInventoryLineResultMapper
{
#pragma warning disable CA1062 // An explicit null guard on result would change exception behavior.
    public static AddInventoryResultDto ToResultDto(this InboundInventoryLineResult result) =>
        new(
            result.Item.Id,
            result.Item.Name,
            result.Item.Barcode,
            result.Batch.Id,
            result.Batch.BatchNumber,
            result.Batch.Quantity,
            result.Inventory.Quantity,
            result.Batch.SupplierId,
            result.StockTransaction.Id,
            result.StockTransaction.PerformedAt);
#pragma warning restore CA1062
}
