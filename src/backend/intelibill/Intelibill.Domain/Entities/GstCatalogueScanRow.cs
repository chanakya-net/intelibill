using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

public sealed class GstCatalogueScanRow : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid ScanId { get; private set; }
    public GstCatalogueSellableKind SellableKind { get; private set; }
    public Guid SellableId { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public string? VariantKey { get; private set; }
    public string? Barcode { get; private set; }
    public string? Uom { get; private set; }
    public long InputVersion { get; private set; }
    public string? LotsVersionHash { get; private set; }
    public decimal? CurrentSellingPrice { get; private set; }
    public string? CurrentHsnCode { get; private set; }
    public GstSupplyClass CurrentSupplyClass { get; private set; } = GstSupplyClass.Taxable;
    public decimal? CurrentTaxRatePercent { get; private set; }
    public bool CurrentTaxIncluded { get; private set; }
    public GstCatalogueScanRowStatus Status { get; private set; } = GstCatalogueScanRowStatus.Pending;
    public string? ProposedHsnCode { get; private set; }
    public GstSupplyClass? ProposedSupplyClass { get; private set; }
    public decimal? ProposedTaxRatePercent { get; private set; }
    public string EvidenceSource { get; private set; } = "None";
    public string? EvidenceSummary { get; private set; }
    public string? EvidenceJson { get; private set; }
    public string? ReviewReasonCode { get; private set; }
    public string? GroupKey { get; private set; }
    public DateTimeOffset? EvaluatedAt { get; private set; }
    public int RowVersion { get; private set; } = 1;

    private GstCatalogueScanRow() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on displayName would change exception behavior.
    public static GstCatalogueScanRow CreatePending(
        Guid shopId,
        Guid scanId,
        GstCatalogueSellableKind sellableKind,
        Guid sellableId,
        string displayName,
        string? variantKey,
        string? barcode,
        string? uom,
        long inputVersion,
        string? lotsVersionHash,
        decimal? currentSellingPrice,
        string? currentHsnCode,
        GstSupplyClass currentSupplyClass,
        decimal? currentTaxRatePercent,
        bool currentTaxIncluded)
    {
        return new GstCatalogueScanRow
        {
            ShopId = shopId,
            ScanId = scanId,
            SellableKind = sellableKind,
            SellableId = sellableId,
            DisplayName = displayName.Trim(),
            VariantKey = variantKey,
            Barcode = barcode,
            Uom = uom,
            InputVersion = inputVersion,
            LotsVersionHash = lotsVersionHash,
            CurrentSellingPrice = currentSellingPrice,
            CurrentHsnCode = currentHsnCode,
            CurrentSupplyClass = currentSupplyClass,
            CurrentTaxRatePercent = currentTaxRatePercent,
            CurrentTaxIncluded = currentTaxIncluded,
            Status = GstCatalogueScanRowStatus.Pending,
            RowVersion = 1,
        };
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public void RecordEvaluation(
        long inputVersion,
        string? lotsVersionHash,
        decimal? currentSellingPrice,
        string? currentHsnCode,
        GstSupplyClass currentSupplyClass,
        decimal? currentTaxRatePercent,
        bool currentTaxIncluded,
        GstCatalogueScanRowStatus status,
        string? proposedHsnCode,
        GstSupplyClass? proposedSupplyClass,
        decimal? proposedTaxRatePercent,
        string evidenceSource,
        string? evidenceSummary,
        string? evidenceJson,
        string? reviewReasonCode,
        string? groupKey,
        DateTimeOffset evaluatedAt)
#pragma warning restore IB1004
    {
        InputVersion = inputVersion;
        LotsVersionHash = lotsVersionHash;
        CurrentSellingPrice = currentSellingPrice;
        CurrentHsnCode = currentHsnCode;
        CurrentSupplyClass = currentSupplyClass;
        CurrentTaxRatePercent = currentTaxRatePercent;
        CurrentTaxIncluded = currentTaxIncluded;
        Status = status;
        ProposedHsnCode = proposedHsnCode;
        ProposedSupplyClass = proposedSupplyClass;
        ProposedTaxRatePercent = proposedTaxRatePercent;
        EvidenceSource = evidenceSource;
        EvidenceSummary = evidenceSummary;
        EvidenceJson = evidenceJson;
        ReviewReasonCode = reviewReasonCode;
        GroupKey = groupKey;
        EvaluatedAt = evaluatedAt;
        RowVersion++;
    }

    public void MarkApplied(DateTimeOffset appliedAt)
    {
        Status = GstCatalogueScanRowStatus.Applied;
        ReviewReasonCode = null;
        EvaluatedAt = appliedAt;
        RowVersion++;
    }

    public void ResetForRetry()
    {
        if (Status == GstCatalogueScanRowStatus.Applied)
        {
            return;
        }

        Status = GstCatalogueScanRowStatus.Pending;
        ReviewReasonCode = null;
        RowVersion++;
    }
}
