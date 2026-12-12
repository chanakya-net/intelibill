using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class InventoryBatchRepository(ApplicationDbContext context)
    : RepositoryBase<InventoryBatch>(context), IInventoryBatchRepository
{
    public async Task<IReadOnlyList<InventoryBatch>> GetForCostUpdateAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct) =>
        await DbSet.Where(batch => batch.ShopId == shopId && ids.Contains(batch.Id)).ToListAsync(ct);

    public async Task<IReadOnlyList<ExpiringBatchAlertReadModel>> GetExpiringBatchAlertsAsync(
        Guid shopId,
        DateOnly today,
        CancellationToken cancellationToken = default)
    {
        var expiryCutoff = today.AddDays(7);

        return await DbSet
            .AsNoTracking()
            .Include(b => b.Item)
            .Where(b =>
                b.ShopId == shopId
                && !b.IsVoided
                && b.Quantity > 0
                && b.ExpiryDate.HasValue
                && b.ExpiryDate.Value >= today
                && b.ExpiryDate.Value <= expiryCutoff)
            .OrderBy(b => b.ExpiryDate)
            .ThenBy(b => b.Item.Name)
            .ThenBy(b => b.BatchNumber)
            .ThenBy(b => b.Id)
            .Take(5)
            .Select(b => new ExpiringBatchAlertReadModel(
                b.Id,
                b.Item.Name,
                b.BatchNumber,
                b.ExpiryDate!.Value,
                b.Quantity))
            .ToListAsync(cancellationToken);
    }

    public IAsyncEnumerable<InventoryBatch> StreamActiveSellableWithItemByShopAsync(
        Guid shopId,
        CancellationToken cancellationToken = default) =>
        DbSet
            .AsNoTracking()
            .Include(b => b.Item)
            .Where(b => b.ShopId == shopId
                && !b.IsVoided
                && b.Quantity > 0
                && b.Item.IsActive)
            .OrderBy(b => b.Item.Name)
            .ThenBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchNumber)
            .AsAsyncEnumerable();

    public async Task<IReadOnlyList<InventoryBatch>> GetByItemAsync(
        Guid shopId,
        Guid itemId,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(b => b.ShopId == shopId && b.ItemId == itemId)
            .OrderBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchNumber)
            .ToListAsync(cancellationToken);

    public async Task<InventoryBatch?> GetByBatchNumberAsync(
        Guid shopId,
        Guid itemId,
        string batchNumber,
        CancellationToken cancellationToken = default)
    {
        var normalizedBatchNumber = batchNumber.Trim();
        // A voided batch may share its number with the active one; callers checking uniqueness
        // must see the active batch when there is one.
        return await DbSet
            .Where(b => b.ShopId == shopId && b.ItemId == itemId && b.BatchNumber == normalizedBatchNumber)
            .OrderBy(b => b.IsVoided)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryBatch>> GetByShopAsync(Guid shopId, CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(b => b.Item)
            .Where(b => b.ShopId == shopId)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<InventoryBatchPage> GetPageAsync(
        InventoryBatchPageFilter filter,
        CancellationToken cancellationToken = default)
    {
        var query = DbSet.AsNoTracking().Where(batch => batch.ShopId == filter.ShopId);
        if (filter.BatchId is { } batchId)
        {
            query = query.Where(batch => batch.Id == batchId);
        }

        if (filter.IsVoided is { } isVoided)
        {
            query = query.Where(batch => batch.IsVoided == isVoided);
        }

        if (filter.From is { } from)
        {
            query = query.Where(batch => batch.CreatedAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(batch => batch.CreatedAt < to);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + EscapeLikePattern(filter.Search.Trim()) + "%";
            query = query.Where(batch =>
                EF.Functions.ILike(batch.Item.Name, pattern, "\\")
                || EF.Functions.ILike(batch.Item.Barcode, pattern, "\\")
                || EF.Functions.ILike(batch.BatchNumber, pattern, "\\"));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new([], 0, 1);
        }

        // A refresh can remove the last row from a filtered page.
        var lastPage = (totalCount - 1) / filter.PageSize + 1;
        var pageNumber = Math.Min(filter.PageNumber, lastPage);
        var items = await query.Include(batch => batch.Item)
            .OrderByDescending(batch => batch.CreatedAt)
            .ThenByDescending(batch => batch.Id)
            .Skip((pageNumber - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .ToListAsync(cancellationToken);
        return new(items, totalCount, pageNumber);
    }

    public async Task<IReadOnlyList<InventoryBatch>> GetByItemIdsAndBatchNumbersAsync(
        Guid shopId,
        IReadOnlyList<Guid> itemIds,
        IReadOnlyList<string> batchNumbers,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(b => b.ShopId == shopId
                && itemIds.Contains(b.ItemId)
                && batchNumbers.Contains(b.BatchNumber))
            .ToListAsync(cancellationToken);

    public async Task<InventoryBatch?> GetByIdWithItemAsync(
        Guid batchId,
        Guid shopId,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Include(b => b.Item)
            .FirstOrDefaultAsync(b => b.Id == batchId && b.ShopId == shopId, cancellationToken);

    public async Task<IReadOnlyList<InventoryBatch>> GetAvailableByBarcodeAsync(
        Guid shopId,
        string barcode,
        CancellationToken cancellationToken = default)
    {
        var normalizedSearchTerm = barcode.Trim();
        return await DbSet
            .AsNoTracking()
            .Include(b => b.Item)
            .Where(b => b.ShopId == shopId
                && (b.Item.Barcode == normalizedSearchTerm || EF.Functions.ILike(b.Item.Name, $"%{normalizedSearchTerm}%"))
                && !b.IsVoided
                && b.Quantity > 0)
            .OrderBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryBatch>> SearchAvailableByProductNameOrBatchNumberAsync(
        Guid shopId,
        string searchTerm,
        CancellationToken cancellationToken = default)
    {
        var normalizedSearchTerm = searchTerm.Trim();
        return await DbSet
            .AsNoTracking()
            .Include(b => b.Item)
            .Where(b => b.ShopId == shopId
                && (EF.Functions.ILike(b.Item.Name, $"%{normalizedSearchTerm}%")
                    || EF.Functions.ILike(b.BatchNumber, $"%{normalizedSearchTerm}%"))
                && !b.IsVoided
                && b.Quantity > 0)
            .OrderBy(b => b.Item.Name)
            .ThenBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchNumber)
            .ToListAsync(cancellationToken);
    }

    // The point-of-sale search: a typed or scanned barcode finds its item, which the inventory search
    // above leaves to its own barcode lookup.
    public async Task<IReadOnlyList<InventoryBatch>> SearchAvailableByNameBatchNumberOrBarcodeAsync(
        Guid shopId,
        string searchTerm,
        CancellationToken cancellationToken = default)
    {
        var normalizedSearchTerm = searchTerm.Trim();
        var escapedTerm = EscapeLikePattern(normalizedSearchTerm);
        var containsPattern = $"%{escapedTerm}%";
        var prefixPattern = $"{escapedTerm}%";

        return await DbSet
            .AsNoTracking()
            .Include(b => b.Item)
            .Where(b => b.ShopId == shopId
                && (EF.Functions.ILike(b.Item.Name, containsPattern, "\\")
                    || EF.Functions.ILike(b.BatchNumber, containsPattern, "\\")
                    || EF.Functions.ILike(b.Item.Barcode, prefixPattern, "\\"))
                && !b.IsVoided
                && b.Quantity > 0)
            .OrderBy(b => b.Item.Name)
            .ThenBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchNumber)
            .ToListAsync(cancellationToken);
    }

    // An explicit PostgreSQL escape character keeps %, _ and backslash literal in ILIKE patterns.
    private static string EscapeLikePattern(string term) => term
        .Replace(@"\", @"\\", StringComparison.Ordinal)
        .Replace("%", @"\%", StringComparison.Ordinal)
        .Replace("_", @"\_", StringComparison.Ordinal);

    public async Task<QuarantineStockValuation> GetQuarantineStockValuationAsync(Guid shopId, CancellationToken cancellationToken = default)
    {
        var value = await DbSet.AsNoTracking().Where(x => x.ShopId == shopId && !x.IsVoided).GroupBy(x => 1)
            .Select(
                x => new
                {
                    Quantity = x.Sum(
                    b => b.QuarantinedQuantity),
                    Value = x.Sum(
                        b => b.QuarantinedQuantity * b.CostPrice)
                }).SingleOrDefaultAsync(cancellationToken);
        return new(value?.Quantity ?? 0m, value?.Value ?? 0m);
    }
    public async Task<decimal> GetStockValueAtCostByShopAsync(
        Guid shopId,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .AsNoTracking()
            .Where(b => b.ShopId == shopId && !b.IsVoided && b.Quantity > 0)
            // Match InventoryBatch.GetProfitCostPrice per batch before summing.
            .SumAsync(b => b.Quantity * Math.Max(0m, b.CostPrice - b.RecoverableTaxPerUnit), cancellationToken);
}
