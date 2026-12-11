using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Expiry;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Inventory.Services;

internal sealed class InboundInventoryLineProcessor(
    IItemResolver itemResolver,
    IItemRepository itemRepository,
    ISupplierResolver supplierResolver,
    IBatchFactory batchFactory,
    IInventoryUpdater inventoryUpdater, BatchExpiryRevisionService expiryDates) : IInboundInventoryLineProcessor
{
    public async Task<ErrorOr<InboundInventoryLineResult>> ProcessAsync(
        Guid shopId,
        InboundInventoryLineInput input,
        Guid actorUserId,
        ItemResolutionContext itemResolutionContext,
        InventoryUpdateContext inventoryUpdateContext,
        CancellationToken cancellationToken)
    {
        var itemOrError = await ResolveItemAsync(shopId, input, actorUserId, itemResolutionContext, cancellationToken);
        if (itemOrError.IsError)
            return itemOrError.Errors;

        var item = itemOrError.Value;

        var quantityCheck = QuantityPolicy.Validate(input.Quantity, item.QuantityScale, item.Uom);
        if (quantityCheck.IsError)
        {
            return Errors.Inventory.FromQuantityCheck(quantityCheck.FirstError, item.Uom, item.QuantityScale);
        }

        var dates = await expiryDates.ValidateReceiptAsync(shopId, item.Id, input.ExpiryDate, input.ManufacturingDate, cancellationToken);
        if (dates.IsError) return dates.Errors;
        var supplierOrError = await supplierResolver.ResolveAsync(shopId, input.SupplierId, cancellationToken);
        if (supplierOrError.IsError)
            return supplierOrError.Errors;

        var batchOrError = await batchFactory.CreateBatchAsync(
            shopId,
            item.Id,
            input,
            supplierOrError.Value,
            actorUserId,
            cancellationToken);

        if (batchOrError.IsError)
            return batchOrError.Errors;

        var inventoryOrError = await inventoryUpdater.GetOrUpdateAsync(
            shopId,
            item.Id,
            input.Quantity,
            actorUserId,
            inventoryUpdateContext,
            cancellationToken);

        if (inventoryOrError.IsError)
            return inventoryOrError.Errors;

        var (batch, stockTransaction, ledgerEntry, receiptValue, mode) = batchOrError.Value;
        if (mode != SalesGstMode.NoGst)
            await UpdateTaxDefaultsAsync(item, input, cancellationToken);

        return new InboundInventoryLineResult(item, batch, stockTransaction, ledgerEntry, inventoryOrError.Value, receiptValue);
    }

    private async Task UpdateTaxDefaultsAsync(Item item, InboundInventoryLineInput input, CancellationToken cancellationToken)
    {
        var hsnCode = string.IsNullOrWhiteSpace(input.HsnCode) ? item.HsnCode : input.HsnCode;
        item.UpdateTaxDefaults(hsnCode, input.TaxRatePercent, input.TaxIncluded);

        if (input.ItemId is not null
            || await itemRepository.GetByBarcodeAsync(item.ShopId, input.Barcode.Trim(), cancellationToken) is not null)
            itemRepository.Update(item);
    }

    private async Task<ErrorOr<Item>> ResolveItemAsync(
        Guid shopId,
        InboundInventoryLineInput input,
        Guid actorUserId,
        ItemResolutionContext itemResolutionContext,
        CancellationToken cancellationToken)
    {
        if (input.ItemId is Guid itemId)
        {
            var items = await itemRepository.GetByIdsAsync(shopId, [itemId], cancellationToken);
            var item = items.SingleOrDefault(i => i.Id == itemId && i.ShopId == shopId);
            return item is null ? Errors.PurchaseOrder.LineItemNotFound : item;
        }

        return await itemResolver.ResolveAsync(
            shopId,
            input.ItemName,
            input.Barcode,
            input.ItemDescription,
            input.Uom,
            actorUserId,
            itemResolutionContext,
            cancellationToken);
    }
}
