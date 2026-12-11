using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class SaleReturnItem : BaseEntity, IQuarantineSource
{
    public Guid SaleReturnId { get; private set; }
    public Guid ShopId { get; private set; }
    public Guid SaleId { get; private set; }
    public Guid SaleItemId { get; private set; }
    public decimal Quantity { get; private set; }
    public SaleReturnCondition? Condition { get; private set; }
    public decimal OriginalCostPrice { get; private set; }
    public decimal OriginalSalesPrice { get; private set; }
    public decimal OriginalTaxRatePercent { get; private set; }
    public bool OriginalIsPriceIncludingTax { get; private set; }
    public decimal MaxRefundAmount { get; private set; }
    public decimal ApprovedRefundAmount { get; private set; }
    public decimal TaxableAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
    public string? Notes { get; private set; }

    // The financial adjustment of this line as posted, apart from its original returned value
    // (MaxRefundAmount/TaxableAmount/TaxAmount). Null until the return posts its snapshot.
    public decimal? AdjustmentTaxableAmount { get; private set; }
    public decimal? AdjustmentTaxAmount { get; private set; }
    public decimal? AdjustmentNonTaxAmount { get; private set; }

    public Guid? QuarantineChangeId { get; private set; }
    public decimal QuarantinedQuantity { get; private set; }
    public string? DispositionReasonCode { get; private set; }
    public string DispositionSourceKind => "SaleReturn";
    public Guid DispositionSourceId => SaleReturnId;

    public void FreezeDisposition(BatchDispositionChange? root)
    {
        if (QuarantineChangeId.HasValue || QuarantinedQuantity != 0 || DispositionReasonCode is not null)
        {
            throw new InvalidOperationException("The original disposition is already recorded.");
        }

        if (root is null)
        {
            return;
        }

        if (!root.IsRootOf(this, Quantity))
        {
            throw new InvalidOperationException("Held goods must name their own exact quarantine root.");
        }

        QuarantineChangeId = root.Id;
        QuarantinedQuantity = root.Quantity;
        DispositionReasonCode = root.ReasonCode;
    }
    private SaleReturnItem() { }

    internal void BelongTo(Guid saleReturnId) => SaleReturnId = saleReturnId;

    internal void PostAccounting(ReturnLineAccounting line)
    {
        AdjustmentTaxableAmount = line.TaxableAmount;
        AdjustmentTaxAmount = line.TaxAmount;
        AdjustmentNonTaxAmount = line.NonTaxAmount;
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    internal static ErrorOr<SaleReturnItem> Create(
        Guid shopId,
        Guid saleId,
        Guid saleItemId,
        decimal quantity,
        SaleReturnCondition? condition,
        decimal originalCostPrice,
        decimal originalSalesPrice,
        decimal originalTaxRatePercent,
        bool originalIsPriceIncludingTax,
        decimal maxRefundAmount,
        decimal approvedRefundAmount,
        decimal taxableAmount,
        decimal taxAmount,
        string? notes)
#pragma warning restore IB1004
    {
        if (quantity <= 0)
        {
            return Error.Validation("SaleReturnItem.QuantityMustBePositive", "Return quantity must be greater than zero.");
        }

        if (originalTaxRatePercent < 0 || originalTaxRatePercent > 100)
        {
            return Error.Validation("SaleReturnItem.TaxRateOutOfRange", "Tax rate must be between 0 and 100.");
        }

        if (originalCostPrice < 0
            || originalSalesPrice < 0 || maxRefundAmount < 0 || approvedRefundAmount < 0 || taxableAmount < 0 || taxAmount < 0)
        {
            return Error.Validation("SaleReturnItem.AmountNegative", "Return line amounts cannot be negative.");
        }

        var normalizedNotes = NormalizeOptional(notes);
        if (approvedRefundAmount > maxRefundAmount && normalizedNotes is null)
        {
            return Error.Validation("SaleReturnItem.RefundExceedsMax", "Approved refund cannot exceed max refund without a note.");
        }

        return new SaleReturnItem
        {
            ShopId = shopId,
            SaleId = saleId,
            SaleItemId = saleItemId,
            Quantity = quantity,
            Condition = condition,
            OriginalCostPrice = originalCostPrice,
            OriginalSalesPrice = originalSalesPrice,
            OriginalTaxRatePercent = originalTaxRatePercent,
            OriginalIsPriceIncludingTax = originalIsPriceIncludingTax,
            MaxRefundAmount = maxRefundAmount,
            ApprovedRefundAmount = approvedRefundAmount,
            TaxableAmount = taxableAmount,
            TaxAmount = taxAmount,
            Notes = normalizedNotes,
        };
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
