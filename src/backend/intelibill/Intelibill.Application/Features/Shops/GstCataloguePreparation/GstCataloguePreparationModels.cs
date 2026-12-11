using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Shops.GstCataloguePreparation;

public sealed record StartGstCatalogueScanRequest(
    TaxRegime? TargetTaxRegime = null,
    string? TargetGstin = null,
    string? TargetStateCode = null,
    DateOnly? TargetEffectiveDate = null);

public sealed record GstCatalogueScanSummaryDto(
    Guid ScanId,
    GstCatalogueScanStatus Status,
    GstCatalogueScanTargetMode TargetMode,
    int? TargetTaxProfileRevision,
    TaxRegime TargetTaxRegime,
    string? TargetGstin,
    string TargetStateCode,
    DateOnly TargetEffectiveDate,
    int TargetMinHsnDigits,
    bool MatchesActiveProfile,
    int TotalCount,
    int ScannedCount,
    int ReadyCount,
    int NeedsReviewCount,
    int AppliedCount,
    int FailedCount,
    string? LastErrorCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record GstCatalogueScanRowDto(
    Guid RowId,
    GstCatalogueSellableKind SellableKind,
    Guid SellableId,
    string DisplayName,
    string? VariantKey,
    string? Barcode,
    string? Uom,
    long InputVersion,
    decimal? CurrentSellingPrice,
    string? CurrentHsnCode,
    GstSupplyClass CurrentSupplyClass,
    decimal? CurrentTaxRatePercent,
    bool CurrentTaxIncluded,
    GstCatalogueScanRowStatus Status,
    string? ProposedHsnCode,
    GstSupplyClass? ProposedSupplyClass,
    decimal? ProposedTaxRatePercent,
    string EvidenceSource,
    string? EvidenceSummary,
    string? ReviewReasonCode,
    string? GroupKey,
    DateTimeOffset? EvaluatedAt,
    int RowVersion);

public sealed record GstCatalogueScanDetailsDto(
    GstCatalogueScanSummaryDto Scan,
    int Page,
    int PageSize,
    int FilteredTotalCount,
    IReadOnlyList<GstCatalogueScanRowDto> Rows);

public sealed record BulkSelectionRowRef(
    Guid RowId,
    int ExpectedRowVersion,
    string? OverrideHsnCode = null,
    GstSupplyClass? OverrideSupplyClass = null,
    decimal? OverrideTaxRatePercent = null);

public sealed record BulkApplyGroupOverride(
    string? HsnCode,
    GstSupplyClass SupplyClass,
    decimal TaxRatePercent);

public sealed record PreviewBulkGstApplyRequest(
    int ActivationRevision,
    string SelectionMode,
    GstCataloguePricePolicy PricePolicy = GstCataloguePricePolicy.KeepSellingPrice,
    IReadOnlyList<BulkSelectionRowRef>? Rows = null,
    IReadOnlyList<Guid>? ExcludedRowIds = null,
    string? GroupKey = null,
    BulkApplyGroupOverride? GroupOverride = null);

public sealed record BulkPreviewRateBreakdownDto(
    decimal TaxRatePercent,
    GstSupplyClass SupplyClass,
    int Count);

public sealed record BulkPreviewSampleRowDto(
    Guid RowId,
    GstCatalogueSellableKind SellableKind,
    Guid SellableId,
    string DisplayName,
    string? ProposedHsnCode,
    GstSupplyClass ProposedSupplyClass,
    decimal ProposedTaxRatePercent,
    decimal? CurrentSellingPrice,
    decimal? ProposedFinalPrice,
    bool RequiresPriceRevalidation);

public sealed record BulkGstApplyPreviewDto(
    Guid ScanId,
    int ActivationRevision,
    GstCataloguePricePolicy PricePolicy,
    int SelectedCount,
    int StaleCount,
    int RevalidationRequiredCount,
    string SelectionHash,
    IReadOnlyList<BulkPreviewRateBreakdownDto> Breakdown,
    IReadOnlyList<BulkPreviewSampleRowDto> Samples,
    IReadOnlyList<BulkSelectionRowRef> ResolvedRows);

public sealed record ExecuteBulkGstApplyRequest(
    string OperationKey,
    int ActivationRevision,
    GstCataloguePricePolicy PricePolicy,
    IReadOnlyList<BulkSelectionRowRef> Rows);

public sealed record BulkApplyRowOutcomeDto(
    Guid RowId,
    GstCatalogueSellableKind SellableKind,
    Guid SellableId,
    string DisplayName,
    string Outcome,
    string? ReasonCode,
    int? ApprovedRevision);

public sealed record BulkGstApplyResultDto(
    Guid BulkApplyId,
    Guid ScanId,
    string OperationKey,
    int ActivationRevision,
    GstCataloguePricePolicy PricePolicy,
    GstCatalogueBulkApplyStatus Status,
    int TotalCount,
    int AppliedCount,
    int StaleCount,
    int FailedCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<BulkApplyRowOutcomeDto> Results);
