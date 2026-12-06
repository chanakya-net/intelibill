using Intelibill.Application.Common.Gst;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Items.DTOs;

public sealed record ItemDto(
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

public sealed record ItemCatalogResultDto(
    IReadOnlyList<ItemDto> Items,
    int TotalCount,
    int PageNumber,
    int PageSize,
    ItemCatalogSummaryDto Summary,
    GstGapCounts? GstGaps = null);

public sealed record ItemCatalogSummaryDto(
    int TotalItems,
    int ActiveItems,
    int InactiveItems,
    int RunningLowStockCount,
    int CriticalStockCount,
    decimal TotalStockValueAtSalesPrice);
