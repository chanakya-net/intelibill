using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Interfaces;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Common.Time;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Inventory.DTOs;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Inventory.Queries.GetInventoryBatches;

public sealed class GetInventoryBatchesQueryHandler(
    IUserRepository userRepository,
    IShopRepository shopRepository,
    IInventoryBatchRepository inventoryBatchRepository,
    IPurchaseReceiptValueRepository purchaseReceiptValueRepository,
    SaleExpiryGuard expiryGuard,
    IBusinessClock clock,
    IExpiryPolicyFence expiryFence,
    IUnitOfWork unitOfWork)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<PaginatedList<InventoryBatchDto>>> Handle(
        GetInventoryBatchesQuery query,
        CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdAsync(query.UserId, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        var shop = await shopRepository.GetByIdAsync(query.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        // Verify user has access to shop
        var membership = await shopRepository.GetMembershipAsync(query.UserId, query.ShopId, cancellationToken);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        return await PostingTransaction.RunAsync<PaginatedList<InventoryBatchDto>>(unitOfWork, async ct =>
        {
            var locked = await expiryFence.AcquireAsync(query.ShopId, false, ct);
            if (locked.IsError)
            {
                return locked.Errors;
            }

            var date = clock.Today(shop.BusinessTimeZoneId);
            if (query.Directory is not { } directory)
            {
                var batches = await inventoryBatchRepository.GetByShopAsync(query.ShopId, ct);
                var receipts = await purchaseReceiptValueRepository.GetByShopAsync(query.ShopId, ct);
                var items = await MapBatchesAsync(query.ShopId, date, batches, receipts, ct);
                return new PaginatedList<InventoryBatchDto>(items, items.Count, 1, items.Count);
            }

            var pageSize = directory.PageSize > 0 ? Math.Min(directory.PageSize, 100) : 10;
            var filter = new InventoryBatchPageFilter(
                query.ShopId,
                Math.Max(directory.PageNumber, 1),
                pageSize,
                directory.Search,
                directory.IsVoided,
                directory.From?.ToUniversalTime(),
                directory.To?.ToUniversalTime(),
                directory.BatchId);
            var page = await inventoryBatchRepository.GetPageAsync(filter, ct);
            if (page.Items.Count == 0)
            {
                return new PaginatedList<InventoryBatchDto>([], page.TotalCount, page.PageNumber, pageSize);
            }

            var pageReceipts = await purchaseReceiptValueRepository.GetByBatchIdsAsync(
                query.ShopId, page.Items.Select(batch => batch.Id).ToArray(), ct);
            var pageItems = await MapBatchesAsync(query.ShopId, date, page.Items, pageReceipts, ct);
            return new PaginatedList<InventoryBatchDto>(pageItems, page.TotalCount, page.PageNumber, pageSize);
        }, cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<IReadOnlyList<InventoryBatchDto>> MapBatchesAsync(
        Guid shopId,
        DateOnly date,
        IReadOnlyList<InventoryBatch> batches,
        IReadOnlyList<PurchaseReceiptValue> receipts,
        CancellationToken cancellationToken)
    {
        var receiptByBatch = receipts.ToDictionary(receipt => receipt.InventoryBatchId);
        var evaluation = await expiryGuard.BeginEvaluationAsync(shopId, date, batches.Select(batch => batch.ItemId), cancellationToken);
        var result = new List<InventoryBatchDto>(batches.Count);
        foreach (var batch in batches)
        {
            var decision = evaluation.EvaluateBatch(batch);
            result.Add(ToDto(batch, receiptByBatch.GetValueOrDefault(batch.Id)) with
            {
                QuarantinedQuantity = batch.QuarantinedQuantity,
                AvailableQuantity = decision.AvailableQuantity,
                Sellability = decision,
            });
        }

        return result;
    }

    private static InventoryBatchDto ToDto(InventoryBatch b, PurchaseReceiptValue? receipt) =>
        new(
            b.Id,
            b.ShopId,
            b.ItemId,
            b.Item.Name,
            b.Item.Barcode,
            b.BatchNumber,
            b.Quantity,
            b.OriginalQuantity,
            b.CostPrice,
            b.Mrp,
            b.SalesPrice,
            b.TaxRatePercent,
            b.TaxIncluded,
            b.PurchaseTaxIncluded,
            b.ExpiryDate,
            b.ManufacturingDate,
            b.SupplierId,
            null, // SupplierName can be fetched if needed
            b.IsVoided,
            b.CreatedAt,
            b.UpdatedAt,
            b.Version,
            receipt?.Id,
            receipt?.OriginalTotalCost,
            receipt?.EffectiveTotalCost,
            receipt?.Version,
            b.Item.Uom,
            b.Item.QuantityScale);
}
