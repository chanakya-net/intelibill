using Intelibill.Shared.Web.Persistence;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Features.Items.Queries.GetItems;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class ItemRepository(ApplicationDbContext context)
    : RepositoryBase<Item>(context), IItemRepository, IItemCatalogRepository
{
    private readonly ApplicationDbContext _context = context;

    public Task<Item?> LockForEditAsync(Guid shopId, Guid itemId, CancellationToken cancellationToken) =>
        _context.LockTrackedAsync(DbSet.Where(row => row.ShopId == shopId && row.Id == itemId).ForUpdate(), itemId, cancellationToken);

    public async Task<Item?> GetByBarcodeAsync(Guid shopId, string barcode, CancellationToken cancellationToken = default) =>
        await DbSet.FirstOrDefaultAsync(i => i.ShopId == shopId && i.Barcode == barcode, cancellationToken);

    public async Task<Item?> GetByNameAsync(Guid shopId, string name, CancellationToken cancellationToken = default)
    {
        var normalizedName = name.Trim();
        return await DbSet.FirstOrDefaultAsync(i => i.ShopId == shopId && i.Name == normalizedName, cancellationToken);
    }

    public async Task<IReadOnlyList<Item>> GetByShopIdAsync(Guid shopId, CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(i => i.ShopId == shopId)
            .OrderBy(i => i.Name)
            .ToListAsync(cancellationToken);

    public IAsyncEnumerable<Item> StreamByShopIdAsync(Guid shopId, CancellationToken cancellationToken = default) =>
        DbSet
            .AsNoTracking()
            .Where(i => i.ShopId == shopId)
            .OrderBy(i => i.Name)
            .AsAsyncEnumerable();

    public async Task<IReadOnlyList<Item>> GetByBarcodesAsync(
        Guid shopId,
        IReadOnlyList<string> barcodes,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(i => i.ShopId == shopId && barcodes.Contains(i.Barcode))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Item>> GetByIdsAsync(
        Guid shopId,
        IReadOnlyList<Guid> itemIds,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(i => i.ShopId == shopId && itemIds.Contains(i.Id))
            .ToListAsync(cancellationToken);

    public async Task<ItemStockHistory> GetStockHistoryAsync(Guid shopId, Guid itemId, CancellationToken cancellationToken = default)
    {
        var hasBatches = await _context.InventoryBatches
            .AnyAsync(b => b.ShopId == shopId && b.ItemId == itemId, cancellationToken);
        var hasMovements = hasBatches || await _context.StockTransactions
            .AnyAsync(t => t.ShopId == shopId && t.ItemId == itemId, cancellationToken);

        return hasMovements ? new ItemStockHistory(true) : ItemStockHistory.None;
    }

    public async Task<ItemCatalogResultReadModel> GetCatalogAsync(
        ItemCatalogFilter filter,
        CancellationToken cancellationToken = default)
    {
        var normalizedSearch = filter.Search?.Trim();
        var normalizedStatus = filter.Status?.Trim().ToLowerInvariant();

        var shopItems = _context.Items
            .AsNoTracking()
            .Where(i => i.ShopId == filter.ShopId);

        var searchedItems = ApplySearchFilter(shopItems, normalizedSearch);
        var statusFiltered = ApplyStatusFilter(searchedItems, normalizedStatus);
        var filteredItems = ApplyGstGapFilter(statusFiltered, filter.GstGap, filter.MinimumHsnDigits);

        var totalCount = await filteredItems.CountAsync(cancellationToken);
        var (summary, gstGaps) = await LoadSummaryAndGapsAsync(shopItems, filter.MinimumHsnDigits, cancellationToken);

        var pageRows = await ProjectCatalogRows(
                filteredItems
                    .OrderBy(item => item.Name)
                    .ThenBy(item => item.Barcode)
                    .ThenBy(item => item.Id)
                    .Skip((filter.PageNumber - 1) * filter.PageSize)
                    .Take(filter.PageSize))
            .ToListAsync(cancellationToken);

        var catalog = pageRows
            .Select(item => new ItemCatalogReadModel(
                item.Id,
                item.Name,
                item.Barcode,
                item.Description,
                item.Uom,
                item.IsActive,
                item.CurrentStock,
                item.UnitPrice,
                item.StockValueAtSalesPrice,
                item.ReorderLevel,
                DeriveStockStatus(item.IsActive, item.CurrentStock, item.ReorderLevel),
                item.HsnCode,
                item.DefaultTaxRatePercent,
                item.DefaultTaxIncluded,
                item.UnitCode,
                item.QuantityScale,
                item.SupplyClass))
            .ToList();

        return new ItemCatalogResultReadModel(catalog, totalCount, summary, gstGaps);
    }

    private async Task<(ItemCatalogSummaryReadModel Summary, GstGapCounts GstGaps)> LoadSummaryAndGapsAsync(
        IQueryable<Item> shopItems,
        int? minimumHsnDigits,
        CancellationToken cancellationToken)
    {
        var rows = await shopItems
            .Select(item => new SummaryRow(
                item.IsActive,
                CurrentStock: _context.Inventory
                    .Where(inv => inv.ShopId == item.ShopId && inv.ItemId == item.Id)
                    .Select(inv => (decimal?)inv.Quantity)
                    .FirstOrDefault() ?? 0m,
                ReorderLevel: _context.Inventory
                    .Where(inv => inv.ShopId == item.ShopId && inv.ItemId == item.Id)
                    .Select(inv => (decimal?)inv.ReorderLevel)
                    .FirstOrDefault() ?? 0m,
                StockValueAtSalesPrice: _context.InventoryBatches
                    .Where(batch => batch.ShopId == item.ShopId && batch.ItemId == item.Id && !batch.IsVoided)
                    .Select(batch => (decimal?)(batch.Quantity * batch.SalesPrice))
                    .Sum() ?? 0m,
                item.HsnCode,
                item.SupplyClass,
                HasZeroRateBatch: _context.InventoryBatches
                    .Any(batch => batch.ShopId == item.ShopId
                        && batch.ItemId == item.Id
                        && !batch.IsVoided
                        && batch.TaxRatePercent == 0m)))
            .ToListAsync(cancellationToken);

        var summary = new ItemCatalogSummaryReadModel(
            TotalItems: rows.Count,
            ActiveItems: rows.Count(r => r.IsActive),
            InactiveItems: rows.Count(r => !r.IsActive),
            RunningLowStockCount: rows.Count(r => r.IsActive && r.CurrentStock > 0m && r.CurrentStock <= r.ReorderLevel),
            CriticalStockCount: rows.Count(r => r.IsActive && r.CurrentStock <= 0m),
            TotalStockValueAtSalesPrice: rows.Sum(r => r.StockValueAtSalesPrice));

        if (minimumHsnDigits is not { } minDigits)
        {
            return (summary, GstGapCounts.Zero);
        }

        var gstGaps = new GstGapCounts(
            MissingHsn: rows.Count(r => r.IsActive && r.SupplyClass != GstSupplyClass.NonGst && HsnCode.Normalize(r.HsnCode) is null),
            ShortHsn: rows.Count(r =>
                r.IsActive
                && r.SupplyClass != GstSupplyClass.NonGst
                && HsnCode.Normalize(r.HsnCode) is { } code
                && !HsnCode.HasAtLeastDigits(code, minDigits)),
            ClassRequired: rows.Count(r => r.IsActive && r.SupplyClass == GstSupplyClass.Taxable && r.HasZeroRateBatch));

        return (summary, gstGaps);
    }

    private IQueryable<CatalogRow> ProjectCatalogRows(IQueryable<Item> query) =>
        query.Select(item => new CatalogRow(
            item.Id,
            item.Name,
            item.Barcode,
            item.Description,
            item.Uom,
            item.IsActive,
            CurrentStock: _context.Inventory
                .Where(inv => inv.ShopId == item.ShopId && inv.ItemId == item.Id)
                .Select(inv => (decimal?)inv.Quantity)
                .FirstOrDefault() ?? 0m,
            ReorderLevel: _context.Inventory
                .Where(inv => inv.ShopId == item.ShopId && inv.ItemId == item.Id)
                .Select(inv => (decimal?)inv.ReorderLevel)
                .FirstOrDefault() ?? 0m,
            UnitPrice: _context.InventoryBatches
                .Where(batch => batch.ShopId == item.ShopId && batch.ItemId == item.Id && !batch.IsVoided)
                .OrderByDescending(batch => batch.CreatedAt)
                .ThenByDescending(batch => batch.Id)
                .Select(batch => (decimal?)batch.SalesPrice)
                .FirstOrDefault(),
            StockValueAtSalesPrice: _context.InventoryBatches
                .Where(batch => batch.ShopId == item.ShopId && batch.ItemId == item.Id && !batch.IsVoided)
                .Select(batch => (decimal?)(batch.Quantity * batch.SalesPrice))
                .Sum() ?? 0m,
            item.HsnCode,
            item.DefaultTaxRatePercent,
            item.DefaultTaxIncluded,
            item.UnitCode,
            item.QuantityScale,
            item.SupplyClass));

    private static IQueryable<Item> ApplySearchFilter(IQueryable<Item> query, string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return query;
        }

        var pattern = $"%{search.Trim()}%";

        return query.Where(i =>
            EF.Functions.ILike(i.Name, pattern)
            || EF.Functions.ILike(i.Barcode, pattern)
            || (i.Description != null && EF.Functions.ILike(i.Description, pattern))
            || EF.Functions.ILike(i.Uom, pattern)
            || (i.HsnCode != null && EF.Functions.ILike(i.HsnCode, pattern)));
    }

    private IQueryable<Item> ApplyGstGapFilter(
        IQueryable<Item> query,
        GstCatalogueGap? gstGap,
        int? minimumHsnDigits)
    {
        if (gstGap is null)
        {
            return query;
        }

        if (minimumHsnDigits is not { } minDigits)
        {
            return query.Where(_ => false);
        }

        return gstGap.Value switch
        {
            GstCatalogueGap.MissingHsn => query.Where(i =>
                i.IsActive
                && i.SupplyClass != GstSupplyClass.NonGst
                && (i.HsnCode == null || i.HsnCode.Trim() == string.Empty)),
            GstCatalogueGap.ShortHsn => query.Where(i =>
                i.IsActive
                && i.SupplyClass != GstSupplyClass.NonGst
                && i.HsnCode != null
                && i.HsnCode.Trim() != string.Empty
                && (i.HsnCode.Trim().Length < minDigits
                    || (i.HsnCode.Trim().Length != 4
                        && i.HsnCode.Trim().Length != 6
                        && i.HsnCode.Trim().Length != 8))),
            GstCatalogueGap.ClassRequired => query.Where(i =>
                i.IsActive
                && i.SupplyClass == GstSupplyClass.Taxable
                && _context.InventoryBatches.Any(b =>
                    b.ShopId == i.ShopId
                    && b.ItemId == i.Id
                    && !b.IsVoided
                    && b.TaxRatePercent == 0m)),
            _ => query.Where(_ => false),
        };
    }

    private IQueryable<Item> ApplyStatusFilter(IQueryable<Item> query, string? status)
    {
        if (string.IsNullOrWhiteSpace(status) || status == "all")
        {
            return query;
        }

        return status switch
        {
            "active" => query.Where(i => i.IsActive),
            "inactive" => query.Where(i => !i.IsActive),
            "instock" => query.Where(i =>
                i.IsActive
                && ((_context.Inventory
                        .Where(inv => inv.ShopId == i.ShopId && inv.ItemId == i.Id)
                        .Select(inv => (decimal?)inv.Quantity)
                        .FirstOrDefault() ?? 0m)
                    > (_context.Inventory
                        .Where(inv => inv.ShopId == i.ShopId && inv.ItemId == i.Id)
                        .Select(inv => (decimal?)inv.ReorderLevel)
                        .FirstOrDefault() ?? 0m))),
            "runninglow" or "reorder" => query.Where(i =>
                i.IsActive
                && (_context.Inventory
                    .Where(inv => inv.ShopId == i.ShopId && inv.ItemId == i.Id)
                    .Select(inv => (decimal?)inv.Quantity)
                    .FirstOrDefault() ?? 0m) > 0m
                && ((_context.Inventory
                        .Where(inv => inv.ShopId == i.ShopId && inv.ItemId == i.Id)
                        .Select(inv => (decimal?)inv.Quantity)
                        .FirstOrDefault() ?? 0m)
                    <= (_context.Inventory
                        .Where(inv => inv.ShopId == i.ShopId && inv.ItemId == i.Id)
                        .Select(inv => (decimal?)inv.ReorderLevel)
                        .FirstOrDefault() ?? 0m))),
            "critical" or "outofstock" => query.Where(i =>
                i.IsActive
                && (_context.Inventory
                    .Where(inv => inv.ShopId == i.ShopId && inv.ItemId == i.Id)
                    .Select(inv => (decimal?)inv.Quantity)
                    .FirstOrDefault() ?? 0m) <= 0m),
            _ => query.Where(_ => false),
        };
    }

    private static string DeriveStockStatus(bool isActive, decimal currentStock, decimal reorderLevel)
    {
        if (!isActive)
        {
            return "inactive";
        }

        if (currentStock <= 0m)
        {
            return "critical";
        }

        if (currentStock <= reorderLevel)
        {
            return "runningLow";
        }

        return "inStock";
    }

    private sealed record SummaryRow(
        bool IsActive,
        decimal CurrentStock,
        decimal ReorderLevel,
        decimal StockValueAtSalesPrice,
        string? HsnCode,
        GstSupplyClass SupplyClass,
        bool HasZeroRateBatch);

    private sealed record CatalogRow(
        Guid Id,
        string Name,
        string Barcode,
        string? Description,
        string Uom,
        bool IsActive,
        decimal CurrentStock,
        decimal ReorderLevel,
        decimal? UnitPrice,
        decimal StockValueAtSalesPrice,
        string? HsnCode,
        decimal DefaultTaxRatePercent,
        bool DefaultTaxIncluded,
        string? UnitCode,
        int QuantityScale,
        GstSupplyClass SupplyClass);
}
