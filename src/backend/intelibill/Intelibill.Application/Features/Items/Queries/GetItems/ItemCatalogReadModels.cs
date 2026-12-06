using Intelibill.Application.Common.Gst;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Items.Queries.GetItems;

public interface IItemCatalogRepository
{
    Task<ItemCatalogResultReadModel> GetCatalogAsync(
        ItemCatalogFilter filter,
        CancellationToken cancellationToken = default);
}

public sealed record ItemCatalogFilter(
    Guid ShopId,
    string? Search,
    string? Status,
    int PageNumber,
    int PageSize,
    GstCatalogueGap? GstGap = null,
    int? MinimumHsnDigits = null);

public sealed record ItemCatalogResultReadModel(
    IReadOnlyList<ItemCatalogReadModel> Items,
    int TotalCount,
    ItemCatalogSummaryReadModel Summary,
    GstGapCounts? GstGaps = null);

public sealed record ItemCatalogReadModel(
    Guid Id,
    string Name,
    string Barcode,
    string? Description,
    string Uom,
    bool IsActive,
    decimal CurrentStock,
    decimal? UnitPrice,
    decimal StockValueAtSalesPrice,
    decimal ReorderLevel,
    string StockStatus,
    string? HsnCode,
    decimal DefaultTaxRatePercent,
    bool DefaultTaxIncluded,
    string? UnitCode,
    int QuantityScale,
    GstSupplyClass SupplyClass = GstSupplyClass.Taxable);

public sealed record ItemCatalogSummaryReadModel(
    int TotalItems,
    int ActiveItems,
    int InactiveItems,
    int RunningLowStockCount,
    int CriticalStockCount,
    decimal TotalStockValueAtSalesPrice);
