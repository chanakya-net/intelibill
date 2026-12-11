using Intelibill.Application.Features.Shops.GstCataloguePreparation;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstCataloguePreparation;

internal sealed partial class GstCatalogueScanRunner
{
    private async Task<bool> EnumerateCataloguePagesAsync(ClaimedGstCatalogueScan claim, CancellationToken ct)
    {
        var pageSize = options.Value.PageSize;
        while (!ct.IsCancellationRequested)
        {
            var outcome = await EnumerateNextPageInTransactionAsync(claim, pageSize, ct);
            if (!outcome.ClaimHeld)
            {
                return false;
            }

            if (!outcome.HasMore)
            {
                return true;
            }
        }
        return false;
    }

    private async Task<(bool ClaimHeld, bool HasMore)> EnumerateNextPageInTransactionAsync(
        ClaimedGstCatalogueScan claim,
        int pageSize,
        CancellationToken ct)
    {
        await unitOfWork.BeginTransactionAsync(ct);
        var committed = false;
        try
        {
            await tenantScope.EnterAsync(claim.ShopId, ct);
            var scan = await LoadClaimedScanAsync(claim, ct);
            if (scan is null)
            {
                return (false, false);
            }

            var leaseUntil = clock.GetUtcNow().AddSeconds(options.Value.LeaseDurationSeconds);
            if (!scan.GoodsEnumerationComplete)
            {
                var items = await repository.GetActiveItemsPageAsync(claim.ShopId, scan.GoodsCursorId, pageSize, ct);
                await StageItemRowsAsync(claim.ShopId, scan.Id, items, ct);
                await unitOfWork.SaveChangesAsync(ct);
                var goodsComplete = items.Count < pageSize;
                var nextCursor = items.Count > 0 ? items[^1].Id : scan.GoodsCursorId;
                var counts = await repository.CountStatusesAsync(claim.ShopId, scan.Id, ct);
                scan.UpdateProgress((nextCursor, goodsComplete), (scan.ServicesCursorId, scan.ServicesEnumerationComplete),
                    (counts.Total, counts.Scanned), (counts.Ready, counts.NeedsReview), counts.Applied, counts.Failed);
                scan.RenewLease(leaseUntil);
                await unitOfWork.SaveChangesAsync(ct);
                await unitOfWork.CommitTransactionAsync(ct);
                committed = true;
                return (true, true);
            }

            if (!scan.ServicesEnumerationComplete)
            {
                var services = await repository.GetActiveServicesPageAsync(claim.ShopId, scan.ServicesCursorId, pageSize, ct);
                await StageServiceRowsAsync(claim.ShopId, scan.Id, services, ct);
                await unitOfWork.SaveChangesAsync(ct);
                var servicesComplete = services.Count < pageSize;
                var nextCursor = services.Count > 0 ? services[^1].Id : scan.ServicesCursorId;
                var counts = await repository.CountStatusesAsync(claim.ShopId, scan.Id, ct);
                scan.UpdateProgress((scan.GoodsCursorId, scan.GoodsEnumerationComplete), (nextCursor, servicesComplete),
                    (counts.Total, counts.Scanned), (counts.Ready, counts.NeedsReview), counts.Applied, counts.Failed);
                scan.RenewLease(leaseUntil);
                await unitOfWork.SaveChangesAsync(ct);
                await unitOfWork.CommitTransactionAsync(ct);
                committed = true;
                return (true, !servicesComplete);
            }

            await unitOfWork.CommitTransactionAsync(ct);
            committed = true;
            return (true, false);
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private async Task StageItemRowsAsync(Guid shopId, Guid scanId, IReadOnlyList<Item> items, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return;
        }

        var itemIds = items.Select(i => i.Id).ToArray();
        var existingIds = (await db.GstCatalogueScanRows
            .AsNoTracking()
            .Where(r => r.ShopId == shopId
                && r.ScanId == scanId
                && r.SellableKind == GstCatalogueSellableKind.Item
                && itemIds.Contains(r.SellableId))
            .Select(r => r.SellableId)
            .ToListAsync(ct)).ToHashSet();

        var batches = (await repository.GetNonVoidedBatchesForItemsAsync(shopId, itemIds, ct))
            .GroupBy(b => b.ItemId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<InventoryBatch>)g.ToList());

        var rows = new List<GstCatalogueScanRow>();
        foreach (var item in items)
        {
            if (existingIds.Contains(item.Id))
            {
                continue;
            }

            var itemBatches = batches.GetValueOrDefault(item.Id, []);
            var lotsHash = GstCatalogueEvidenceEvaluator.ComputeLotsVersionHash(itemBatches);
            decimal? sellingPrice = itemBatches.Count > 0 ? itemBatches[0].SalesPrice : null;
            var currentRate = itemBatches.Count > 0 ? itemBatches[0].TaxRatePercent : item.DefaultTaxRatePercent;
            var currentIncluded = itemBatches.Count > 0 ? itemBatches[0].TaxIncluded : item.DefaultTaxIncluded;

            rows.Add(GstCatalogueScanRow.CreatePending(
                shopId,
                scanId,
                GstCatalogueSellableKind.Item,
                item.Id,
                item.Name,
                GstCatalogueEvidenceEvaluator.BuildVariantKey(item.Name, item.Uom, item.Barcode),
                string.IsNullOrWhiteSpace(item.Barcode) ? null : item.Barcode,
                item.Uom,
                item.Version,
                lotsHash,
                sellingPrice,
                item.HsnCode,
                item.SupplyClass,
                currentRate,
                currentIncluded));
        }

        if (rows.Count > 0)
        {
            await repository.AddRowsAsync(rows, ct);
        }
    }

    private async Task StageServiceRowsAsync(Guid shopId, Guid scanId, IReadOnlyList<Service> services, CancellationToken ct)
    {
        if (services.Count == 0)
        {
            return;
        }

        var serviceIds = services.Select(s => s.Id).ToArray();
        var existingIds = (await db.GstCatalogueScanRows
            .AsNoTracking()
            .Where(r => r.ShopId == shopId
                && r.ScanId == scanId
                && r.SellableKind == GstCatalogueSellableKind.Service
                && serviceIds.Contains(r.SellableId))
            .Select(r => r.SellableId)
            .ToListAsync(ct)).ToHashSet();

        var rows = new List<GstCatalogueScanRow>();
        foreach (var service in services)
        {
            if (existingIds.Contains(service.Id))
            {
                continue;
            }

            rows.Add(GstCatalogueScanRow.CreatePending(
                shopId,
                scanId,
                GstCatalogueSellableKind.Service,
                service.Id,
                service.Name,
                GstCatalogueEvidenceEvaluator.BuildVariantKey(service.Name, "NA", service.Code),
                service.Code,
                "NA",
                service.Version,
                null,
                service.Price,
                service.HsnCode,
                service.SupplyClass,
                service.TaxRatePercent,
                service.TaxIncluded));
        }

        if (rows.Count > 0)
        {
            await repository.AddRowsAsync(rows, ct);
        }
    }
}
