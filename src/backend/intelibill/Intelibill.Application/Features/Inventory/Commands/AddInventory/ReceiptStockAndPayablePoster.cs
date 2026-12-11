using Intelibill.Application.Features.Sales.Services;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Inventory.Commands.AddInventory;

/// <summary>Stages a receipt's batch, its In movement, its posted value and the supplier payable it raises.</summary>
public sealed class ReceiptStockAndPayablePoster(
    IInventoryBatchRepository inventoryBatchRepository,
    IStockTransactionRepository stockTransactionRepository,
    ISupplierLedgerEntryRepository supplierLedgerEntryRepository,
    IPurchaseReceiptValueRepository purchaseReceiptValueRepository,
    IBusinessClock businessClock)
{
    internal async Task<ErrorOr<InventoryBatch>> StageBatchAsync(
        AddInventoryCommand command,
        Item item,
        Supplier effectiveSupplier,
        SalesGstMode salesGstMode,
        CancellationToken cancellationToken)
    {
        var batchResult = InventoryBatch.Create(
            command.ActiveShopId,
            item.Id,
            command.BatchNumber,
            command.Quantity,
            ComputeUnitCost(command.TotalPurchaseCost, command.Quantity),
            command.Mrp,
            command.SalesPrice,
            salesGstMode == SalesGstMode.NoGst ? 0m : command.TaxRatePercent,
            salesGstMode != SalesGstMode.NoGst && command.TaxIncluded,
            command.ExpiryDate,
            command.ManufacturingDate,
            effectiveSupplier.Id,
            command.ActorUserId,
            command.PurchaseTaxIncluded);

        if (batchResult.IsError)
        {
            return batchResult.Errors;
        }

        var batch = batchResult.Value;
        await inventoryBatchRepository.AddAsync(batch, cancellationToken);

        return batch;
    }

    internal async Task<ErrorOr<StockTransaction>> StageStockTransactionAsync(
        AddInventoryCommand command,
        Item item,
        InventoryBatch batch,
        DateTimeOffset performedAt,
        CancellationToken cancellationToken)
    {
        var stockTransactionResult = StockTransaction.Create(
            command.ActiveShopId,
            item.Id,
            batch.Id,
            StockTransactionType.In,
            command.Quantity,
            command.ReferenceNumber,
            command.Notes,
            performedAt,
            command.ActorUserId,
            command.ActorUserId);

        if (stockTransactionResult.IsError)
        {
            return stockTransactionResult.Errors;
        }

        var stockTransaction = stockTransactionResult.Value;
        await stockTransactionRepository.AddAsync(stockTransaction, cancellationToken);

        return stockTransaction;
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal async Task<ErrorOr<Success>> StageReceiptValueAsync(
        AddInventoryCommand command,
        Shop shop,
        Item item,
        InventoryBatch batch,
        Supplier effectiveSupplier,
        decimal ledgerAmount,
        DateTimeOffset performedAt,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        // The receipt's total as posted, kept so a later correction or void works from it rather
        // than from the rounded unit cost.
        var receiptValueResult = PurchaseReceiptValue.Create(
            command.ActiveShopId,
            batch.Id,
            item.Id,
            effectiveSupplier.Id,
            command.Quantity,
            ledgerAmount,
            command.ReferenceNumber,
            performedAt,
            command.ActorUserId,
            shop.SupplierPayableBasis);

        if (receiptValueResult.IsError)
        {
            return receiptValueResult.Errors;
        }

        await purchaseReceiptValueRepository.AddAsync(receiptValueResult.Value, cancellationToken);

        return Result.Success;
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal async Task<ErrorOr<Success>> StageSupplierLedgerEntryAsync(
        AddInventoryCommand command,
        Shop shop,
        InventoryBatch batch,
        Supplier effectiveSupplier,
        decimal ledgerAmount,
        DateTimeOffset performedAt,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        var isSystemSupplier = command.SupplierId is null;

        // A free receipt (sample, bonus stock) owes the supplier nothing: no zero-value payable.
        if (ledgerAmount != 0 && shop.SupplierPayableBasis == SupplierPayableBasis.ReceiptLots)
        {
            var ledgerResult = SupplierLedgerEntry.Create(
                command.ActiveShopId,
                effectiveSupplier.Id,
                batch.Id,
                SupplierLedgerEntryType.GoodsReceived,
                ledgerAmount,
                businessClock.GetBusinessDate(performedAt, shop.BusinessTimeZoneId),
                isSystemSupplier ? "Receipt with no supplier assigned" : null,
                command.ActorUserId);

            if (ledgerResult.IsError)
            {
                return Errors.Inventory.SupplierLedgerEntryInvalid;
            }

            await supplierLedgerEntryRepository.AddAsync(ledgerResult.Value, cancellationToken);
        }

        return Result.Success;
    }

    private static decimal ComputeUnitCost(decimal totalPurchaseCost, decimal quantity) =>
        decimal.Round(totalPurchaseCost / quantity, 2, MidpointRounding.AwayFromZero);
}
