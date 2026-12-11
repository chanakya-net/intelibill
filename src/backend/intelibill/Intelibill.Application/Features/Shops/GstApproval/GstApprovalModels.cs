using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Shops.GstApproval;

public sealed record ApproveLotGstOverride(
    Guid BatchId,
    uint ExpectedBatchVersion,
    decimal? TaxRatePercent = null,
    GstCataloguePricePolicy? PricePolicy = null,
    decimal? SalesPrice = null);

public sealed record ApproveItemGstRequest(
    Guid ItemId,
    uint ExpectedItemVersion,
    int ExpectedActivationRevision,
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal DefaultTaxRatePercent,
    GstCataloguePricePolicy PricePolicy = GstCataloguePricePolicy.KeepSellingPrice,
    IReadOnlyList<ApproveLotGstOverride>? LotOverrides = null);

public sealed record ApproveServiceGstRequest(
    Guid ServiceId,
    uint ExpectedServiceVersion,
    int ExpectedActivationRevision,
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal TaxRatePercent,
    GstCataloguePricePolicy PricePolicy = GstCataloguePricePolicy.KeepSellingPrice,
    decimal? Price = null);

public sealed record ApprovedLotResultDto(
    Guid BatchId,
    string BatchNumber,
    uint NewVersion,
    decimal SalesPrice,
    decimal TaxRatePercent,
    bool TaxIncluded,
    decimal CustomerFinalPrice);

public sealed record ApproveSellableResultDto(
    GstCatalogueSellableKind Kind,
    Guid SellableId,
    uint NewVersion,
    int ApprovedRevision,
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal TaxRatePercent,
    bool TaxIncluded,
    decimal? RepresentativeFinalPrice,
    IReadOnlyList<ApprovedLotResultDto> Lots);

public sealed record PendingGstLotDto(
    Guid BatchId,
    string BatchNumber,
    decimal Quantity,
    decimal SalesPrice,
    decimal Mrp,
    decimal TaxRatePercent,
    bool TaxIncluded,
    uint Version);

public sealed record PendingGstItemDto(
    Guid ItemId,
    string Name,
    string Barcode,
    string Uom,
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal DefaultTaxRatePercent,
    bool DefaultTaxIncluded,
    uint Version,
    int? SalesGstApprovedRevision,
    IReadOnlyList<PendingGstLotDto> Lots);

public sealed record PendingGstServiceDto(
    Guid ServiceId,
    string Code,
    string Name,
    decimal Price,
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal TaxRatePercent,
    bool TaxIncluded,
    uint Version,
    int? SalesGstApprovedRevision);

public sealed record PendingGstApprovalSummaryDto(
    int TaxProfileRevision,
    int? GstConversionRevision,
    TaxRegime TaxRegime,
    int? MinimumHsnDigits,
    int PendingItemCount,
    int PendingServiceCount,
    IReadOnlyList<PendingGstItemDto> Items,
    IReadOnlyList<PendingGstServiceDto> Services);
