using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class GstCataloguePreparationRepository(ApplicationDbContext db)
    : IGstCataloguePreparationRepository
{
    public Task<GstCatalogueScan?> FindActiveScanByFingerprintAsync(
        Guid shopId,
        string targetFingerprint,
        CancellationToken ct = default) =>
        db.GstCatalogueScans
            .Where(s => s.ShopId == shopId
                && s.TargetFingerprint == targetFingerprint
                && s.Status != GstCatalogueScanStatus.Superseded
                && s.Status != GstCatalogueScanStatus.Failed)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<GstCatalogueScan?> GetLatestScanAsync(Guid shopId, CancellationToken ct = default) =>
        db.GstCatalogueScans
            .AsNoTracking()
            .Where(s => s.ShopId == shopId)
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync(ct);

    public Task<GstCatalogueScan?> GetScanByIdAsync(Guid shopId, Guid scanId, CancellationToken ct = default) =>
        db.GstCatalogueScans
            .FirstOrDefaultAsync(s => s.ShopId == shopId && s.Id == scanId, ct);

    public async Task AddScanAsync(GstCatalogueScan scan, CancellationToken ct = default) =>
        await db.GstCatalogueScans.AddAsync(scan, ct);

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<(IReadOnlyList<GstCatalogueScanRow> Rows, int TotalCount)> GetRowsPageAsync(
        Guid shopId,
        Guid scanId,
        GstCatalogueScanRowStatus? status,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
#pragma warning restore IB1004
    {
        var query = db.GstCatalogueScanRows
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && r.ScanId == scanId);

        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var escaped = search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);
            var pattern = $"%{escaped}%";
            query = query.Where(r =>
                EF.Functions.ILike(r.DisplayName, pattern, "\\")
                || (r.Barcode != null && EF.Functions.ILike(r.Barcode, pattern, "\\"))
                || (r.ProposedHsnCode != null && EF.Functions.ILike(r.ProposedHsnCode, pattern, "\\"))
                || (r.CurrentHsnCode != null && EF.Functions.ILike(r.CurrentHsnCode, pattern, "\\")));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderBy(r => r.Status)
            .ThenBy(r => r.DisplayName)
            .ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (rows, total);
    }

    public async Task<IReadOnlyList<GstCatalogueScanRow>> GetRowsByIdsAsync(
        Guid shopId,
        Guid scanId,
        IReadOnlyCollection<Guid> rowIds,
        CancellationToken ct = default)
    {
        if (rowIds.Count == 0)
        {
            return [];
        }

        return await db.GstCatalogueScanRows
            .Where(r => r.ShopId == shopId && r.ScanId == scanId && rowIds.Contains(r.Id))
            .OrderBy(r => r.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<GstCatalogueScanRow>> GetRowsByStatusAsync(
        Guid shopId,
        Guid scanId,
        GstCatalogueScanRowStatus status,
        CancellationToken ct = default) =>
        await db.GstCatalogueScanRows
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && r.ScanId == scanId && r.Status == status)
            .OrderBy(r => r.DisplayName)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<GstCatalogueScanRow>> GetRowsByGroupKeyAsync(
        Guid shopId,
        Guid scanId,
        string groupKey,
        CancellationToken ct = default) =>
        await db.GstCatalogueScanRows
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && r.ScanId == scanId && r.GroupKey == groupKey)
            .OrderBy(r => r.DisplayName)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<GstCatalogueScanRow>> GetPendingRowsAsync(
        Guid shopId,
        Guid scanId,
        int take,
        CancellationToken ct = default) =>
        await db.GstCatalogueScanRows
            .Where(r => r.ShopId == shopId && r.ScanId == scanId && r.Status == GstCatalogueScanRowStatus.Pending)
            .OrderBy(r => r.Id)
            .Take(take)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<GstCatalogueScanRow>> GetRetryableRowsAsync(
        Guid shopId,
        Guid scanId,
        bool includeNeedsReview,
        CancellationToken ct = default) =>
        await db.GstCatalogueScanRows
            .Where(r => r.ShopId == shopId
                && r.ScanId == scanId
                && (r.Status == GstCatalogueScanRowStatus.FailedLookup
                    || (includeNeedsReview && r.Status == GstCatalogueScanRowStatus.NeedsReview)))
            .ToListAsync(ct);

    public async Task AddRowsAsync(IEnumerable<GstCatalogueScanRow> rows, CancellationToken ct = default) =>
        await db.GstCatalogueScanRows.AddRangeAsync(rows, ct);

    public async Task<GstCatalogueScanStatusCounts> CountStatusesAsync(
        Guid shopId,
        Guid scanId,
        CancellationToken ct = default)
    {
        var grouped = await db.GstCatalogueScanRows
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && r.ScanId == scanId)
            .GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var total = grouped.Sum(g => g.Count);
        var pending = grouped.FirstOrDefault(g => g.Status == GstCatalogueScanRowStatus.Pending)?.Count ?? 0;
        var ready = grouped.FirstOrDefault(g => g.Status == GstCatalogueScanRowStatus.ReadyToApply)?.Count ?? 0;
        var needsReview = grouped.FirstOrDefault(g => g.Status == GstCatalogueScanRowStatus.NeedsReview)?.Count ?? 0;
        var applied = grouped.FirstOrDefault(g => g.Status == GstCatalogueScanRowStatus.Applied)?.Count ?? 0;
        var failed = grouped.FirstOrDefault(g => g.Status == GstCatalogueScanRowStatus.FailedLookup)?.Count ?? 0;
        return new GstCatalogueScanStatusCounts(total, total - pending, ready, needsReview, applied, failed);
    }

    public async Task<IReadOnlyList<Item>> GetActiveItemsPageAsync(
        Guid shopId,
        Guid? afterItemId,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = db.Items
            .AsNoTracking()
            .Where(i => i.ShopId == shopId && i.IsActive);

        if (afterItemId.HasValue)
        {
            query = query.Where(i => i.Id.CompareTo(afterItemId.Value) > 0);
        }

        return await query
            .OrderBy(i => i.Id)
            .Take(pageSize)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Service>> GetActiveServicesPageAsync(
        Guid shopId,
        Guid? afterServiceId,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = db.Services
            .AsNoTracking()
            .Where(s => s.ShopId == shopId && s.IsActive);

        if (afterServiceId.HasValue)
        {
            query = query.Where(s => s.Id.CompareTo(afterServiceId.Value) > 0);
        }

        return await query
            .OrderBy(s => s.Id)
            .Take(pageSize)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<InventoryBatch>> GetNonVoidedBatchesForItemsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken ct = default)
    {
        if (itemIds.Count == 0)
        {
            return [];
        }

        return await db.InventoryBatches
            .AsNoTracking()
            .Where(b => b.ShopId == shopId && !b.IsVoided && itemIds.Contains(b.ItemId))
            .OrderBy(b => b.ItemId)
            .ThenBy(b => b.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SupplierBillItemTaxEvidence>> GetSupplierTaxEvidenceForItemsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken ct = default)
    {
        if (itemIds.Count == 0)
        {
            return [];
        }

        return await (
            from line in db.SupplierBillLines.AsNoTracking()
            join bill in db.SupplierBills.AsNoTracking() on line.SupplierBillId equals bill.Id
            where line.ShopId == shopId
                && bill.ShopId == shopId
                && bill.Status == SupplierBillStatus.Recorded
                && line.ItemId != null
                && itemIds.Contains(line.ItemId.Value)
            orderby bill.SupplierDocumentDate descending
            select new SupplierBillItemTaxEvidence(
                line.ItemId!.Value,
                line.HsnSac,
                line.RatePercent,
                bill.SupplierDocumentDate))
            .ToListAsync(ct);
    }

    public Task<GstCatalogueBulkApply?> FindBulkApplyByOperationKeyAsync(
        Guid shopId,
        string operationKey,
        CancellationToken ct = default) =>
        db.GstCatalogueBulkApplies
            .FirstOrDefaultAsync(a => a.ShopId == shopId && a.OperationKey == operationKey, ct);

    public Task<GstCatalogueBulkApply?> GetBulkApplyByIdAsync(
        Guid shopId,
        Guid bulkApplyId,
        CancellationToken ct = default) =>
        db.GstCatalogueBulkApplies
            .FirstOrDefaultAsync(a => a.ShopId == shopId && a.Id == bulkApplyId, ct);

    public async Task AddBulkApplyAsync(GstCatalogueBulkApply bulkApply, CancellationToken ct = default) =>
        await db.GstCatalogueBulkApplies.AddAsync(bulkApply, ct);
}
