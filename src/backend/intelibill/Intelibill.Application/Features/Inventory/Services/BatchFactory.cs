using Intelibill.Application.Features.Sales.Services;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Inventory.Commands.AddInventoryBatch;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Inventory.Services;

internal sealed class BatchFactory(
    IInventoryBatchRepository inventoryBatchRepository,
    IStockTransactionRepository stockTransactionRepository,
    ISupplierLedgerEntryRepository supplierLedgerEntryRepository,
    IPurchaseReceiptValueRepository purchaseReceiptValueRepository,
    IShopRepository shopRepository,
    IBusinessClock businessClock) : IBatchFactory
{
    public async Task<ErrorOr<BatchCreationResult>> CreateBatchAsync(
        Guid shopId,
        Guid itemId,
        InboundInventoryLineInput row,
        Supplier supplier,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        var normalizedBatchNumber = row.BatchNumber.Trim();

        var existingBatch = await inventoryBatchRepository.GetByBatchNumberAsync(
            shopId, itemId, normalizedBatchNumber, cancellationToken);

        if (existingBatch is not null && !existingBatch.IsVoided)
        {
            return Errors.Inventory.BatchNumberAlreadyExists;
        }

        var shop = await shopRepository.GetByIdAsync(shopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var isSystemSupplier = row.SupplierId is null;

        var salesGstMode = SalesGstPolicy.From(shop.TaxRegime);
        var batchOrError = await AddBatchAsync(
            new BatchIdentity(shopId, itemId, normalizedBatchNumber), row, supplier, actorUserId, salesGstMode, cancellationToken);
        if (batchOrError.IsError)
        {
            return batchOrError.Errors;
        }

        var batch = batchOrError.Value;

        var performedAt = (row.PerformedAt ?? businessClock.UtcNow).ToUniversalTime();

        var stockTransactionOrError = await AddStockTransactionAsync(
            shopId, itemId, batch, row, (performedAt, actorUserId), cancellationToken);
        if (stockTransactionOrError.IsError)
        {
            return stockTransactionOrError.Errors;
        }

        var stockTransaction = stockTransactionOrError.Value;

        var ledgerAmount = decimal.Round(row.TotalPurchaseCost, 2, MidpointRounding.AwayFromZero);

        var receiptValueOrError = await AddReceiptValueAsync(
            shop, new ReceiptLine(itemId, batch, row), supplier, ledgerAmount, (performedAt, actorUserId), cancellationToken);
        if (receiptValueOrError.IsError)
        {
            return receiptValueOrError.Errors;
        }

        var receiptValue = receiptValueOrError.Value;

        // A free receipt (sample, bonus stock) owes the supplier nothing: no zero-value payable.
        if (ledgerAmount == 0 || receiptValue.PayableBasis == SupplierPayableBasis.SupplierBills)
        {
            return new BatchCreationResult(batch, stockTransaction, null, receiptValue, salesGstMode);
        }

        var ledgerEntryOrError = await AddSupplierLedgerEntryAsync(
            new ReceiptPayable(shopId, supplier, batch, ledgerAmount),
            performedAt,
            shop.BusinessTimeZoneId,
            isSystemSupplier,
            actorUserId,
            cancellationToken);
        if (ledgerEntryOrError.IsError)
        {
            return ledgerEntryOrError.Errors;
        }

        return new BatchCreationResult(batch, stockTransaction, ledgerEntryOrError.Value, receiptValue, salesGstMode);
    }

    private readonly record struct BatchIdentity(
        Guid ShopId,
        Guid ItemId,
        string NormalizedBatchNumber);

    private async Task<ErrorOr<InventoryBatch>> AddBatchAsync(
        BatchIdentity batchIdentity,
        InboundInventoryLineInput row,
        Supplier supplier,
        Guid actorUserId,
        SalesGstMode salesGstMode,
        CancellationToken cancellationToken)
    {
        var (shopId, itemId, normalizedBatchNumber) = batchIdentity;

        var batchResult = InventoryBatch.Create(
            shopId,
            itemId,
            normalizedBatchNumber,
            row.Quantity,
            ComputeUnitCost(row.TotalPurchaseCost, row.Quantity),
            row.Mrp,
            row.SalesPrice,
            salesGstMode == SalesGstMode.NoGst ? 0m : row.TaxRatePercent,
            salesGstMode != SalesGstMode.NoGst && row.TaxIncluded,
            row.ExpiryDate,
            row.ManufacturingDate,
            supplier.Id,
            actorUserId,
            row.PurchaseTaxIncluded);

        if (batchResult.IsError)
        {
            return batchResult.Errors;
        }

        var batch = batchResult.Value;
        await inventoryBatchRepository.AddAsync(batch, cancellationToken);
        return batch;
    }

    private async Task<ErrorOr<StockTransaction>> AddStockTransactionAsync(
        Guid shopId,
        Guid itemId,
        InventoryBatch batch,
        InboundInventoryLineInput row,
        (DateTimeOffset PerformedAt, Guid ActorUserId) posting,
        CancellationToken cancellationToken)
    {
        var (performedAt, actorUserId) = posting;

        var stockTransactionResult = StockTransaction.Create(
            shopId,
            itemId,
            batch.Id,
            StockTransactionType.In,
            row.Quantity,
            row.ReferenceNumber,
            row.Notes,
            performedAt,
            actorUserId,
            actorUserId);

        if (stockTransactionResult.IsError)
        {
            return stockTransactionResult.Errors;
        }

        var stockTransaction = stockTransactionResult.Value;
        await stockTransactionRepository.AddAsync(stockTransaction, cancellationToken);
        return stockTransaction;
    }

    private readonly record struct ReceiptLine(
        Guid ItemId,
        InventoryBatch Batch,
        InboundInventoryLineInput Row);

    private async Task<ErrorOr<PurchaseReceiptValue>> AddReceiptValueAsync(
        Shop shop,
        ReceiptLine receiptLine,
        Supplier supplier,
        decimal ledgerAmount,
        (DateTimeOffset PerformedAt, Guid ActorUserId) posting,
        CancellationToken cancellationToken)
    {
        var (itemId, batch, row) = receiptLine;
        var (performedAt, actorUserId) = posting;

        // The total is kept as entered (to the paisa), so later corrections and voids work from what
        // the payable was posted with rather than from the rounded unit cost.
        var receiptValueResult = PurchaseReceiptValue.Create(
            shop.Id,
            batch.Id,
            itemId,
            supplier.Id,
            row.Quantity,
            ledgerAmount,
            row.ReferenceNumber,
            performedAt,
            actorUserId,
            shop.SupplierPayableBasis);

        if (receiptValueResult.IsError)
        {
            return receiptValueResult.Errors;
        }

        var receiptValue = receiptValueResult.Value;
        await purchaseReceiptValueRepository.AddAsync(receiptValue, cancellationToken);
        return receiptValue;
    }

    private readonly record struct ReceiptPayable(
        Guid ShopId,
        Supplier Supplier,
        InventoryBatch Batch,
        decimal LedgerAmount);

    private async Task<ErrorOr<SupplierLedgerEntry>> AddSupplierLedgerEntryAsync(
        ReceiptPayable receiptPayable,
        DateTimeOffset performedAt,
        string businessTimeZoneId,
        bool isSystemSupplier,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        var (shopId, supplier, batch, ledgerAmount) = receiptPayable;

        var ledgerResult = SupplierLedgerEntry.Create(
            shopId,
            supplier.Id,
            batch.Id,
            SupplierLedgerEntryType.GoodsReceived,
            ledgerAmount,
            businessClock.GetBusinessDate(performedAt, businessTimeZoneId),
            isSystemSupplier ? "Receipt with no supplier assigned" : null,
            actorUserId);

        if (ledgerResult.IsError)
        {
            return Errors.Inventory.SupplierLedgerEntryInvalid;
        }

        var ledgerEntry = ledgerResult.Value;
        await supplierLedgerEntryRepository.AddAsync(ledgerEntry, cancellationToken);
        return ledgerEntry;
    }

    public Task<ErrorOr<BatchCreationResult>> CreateBatchAsync(
        Guid shopId,
        Guid itemId,
        AddInventoryBatchRowCommand row,
        Supplier supplier,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        CreateBatchAsync(shopId, itemId, row.ToInboundInput(), supplier, actorUserId, cancellationToken);

    private static decimal ComputeUnitCost(decimal totalPurchaseCost, decimal quantity) =>
        decimal.Round(totalPurchaseCost / quantity, 2, MidpointRounding.AwayFromZero);
}
