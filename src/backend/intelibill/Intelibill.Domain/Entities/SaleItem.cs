using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class SaleItem : BaseEntity
{
    public Guid SaleId { get; private set; }
    public Guid ShopId { get; private set; }
    public SaleLineType LineType { get; private set; }
    public Guid? ItemId { get; private set; }
    public Guid? InventoryBatchId { get; private set; }
    public Guid? ServiceId { get; private set; }
    public string LineName { get; private set; } = string.Empty;
    public string LineCode { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public decimal CostPrice { get; private set; }
    public decimal SalesPrice { get; private set; }
    public decimal Mrp { get; private set; }
    public decimal TaxRatePercent { get; private set; }
    public bool IsPriceIncludingTax { get; private set; }
    public bool HasPriceMismatch { get; private set; }
    public decimal OriginalSalesPrice { get; private set; }
    public decimal FinalSalesPrice { get; private set; }
    public decimal PreTaxAmountBeforeDiscount { get; private set; }
    public decimal ItemDiscountAmount { get; private set; }
    public decimal SaleDiscountAmount { get; private set; }
    public decimal TaxableAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
    public decimal TotalAmount { get; private set; }
    public Guid? ConfiguredBatchRuleId { get; private set; }
    public decimal? ConfiguredBatchRulePercentage { get; private set; }
    public InstantDiscountType ItemDiscountOverrideType { get; private set; }
    public decimal ItemDiscountOverrideValue { get; private set; }
    public string? HsnCode { get; private set; }

    private SaleItem() { }

    /// <summary>
    /// Undiscounted tax-inclusive line price: shelf gross for tax-inclusive taxed lines, or
    /// undiscounted pre-tax amount plus tax on that undiscounted pre-tax amount otherwise.
    /// </summary>
    public decimal GrossAmountBeforeDiscount()
    {
        if (IsPriceIncludingTax && TaxRatePercent > 0m)
        {
            return decimal.Round(Quantity * SalesPrice, 2, MidpointRounding.AwayFromZero);
        }

        var undiscountedTax = decimal.Round(
            PreTaxAmountBeforeDiscount * TaxRatePercent / 100m,
            2,
            MidpointRounding.AwayFromZero);
        return decimal.Round(
            PreTaxAmountBeforeDiscount + undiscountedTax,
            2,
            MidpointRounding.AwayFromZero);
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    internal static SaleItem CreateGoods(
        Guid shopId,
        Guid itemId,
        Guid inventoryBatchId,
        string lineName,
        string lineCode,
        decimal quantity,
        decimal costPrice,
        decimal salesPrice,
        decimal mrp,
        decimal taxRatePercent,
        bool isPriceIncludingTax,
        bool hasPriceMismatch,
        decimal? originalSalesPrice = null,
        decimal? finalSalesPrice = null,
        decimal? preTaxAmountBeforeDiscount = null,
        decimal itemDiscountAmount = 0m,
        decimal saleDiscountAmount = 0m,
        decimal? taxableAmount = null,
        decimal? taxAmount = null,
        decimal? totalAmount = null,
        Guid? configuredBatchRuleId = null,
        decimal? configuredBatchRulePercentage = null,
        InstantDiscountType itemDiscountOverrideType = InstantDiscountType.None,
        decimal itemDiscountOverrideValue = 0m,
        string? hsnCode = null)
#pragma warning restore IB1004
    {
        var (originalUnitPrice, effectiveFinalUnitPrice, effectivePreTaxAmountBeforeDiscount,
            effectiveTaxAmount, effectiveTaxableAmount, effectiveTotalAmount) = CalculateLineAmounts(
                quantity,
                (salesPrice, originalSalesPrice, finalSalesPrice),
                (taxRatePercent, isPriceIncludingTax),
                (itemDiscountAmount, saleDiscountAmount),
                (preTaxAmountBeforeDiscount, taxAmount, taxableAmount, totalAmount));

        return new SaleItem
        {
            ShopId = shopId,
            LineType = SaleLineType.Goods,
            ItemId = itemId,
            InventoryBatchId = inventoryBatchId,
            ServiceId = null,
            LineName = lineName.Trim(),
            LineCode = lineCode.Trim(),
            Quantity = quantity,
            CostPrice = costPrice,
            SalesPrice = salesPrice,
            Mrp = mrp,
            TaxRatePercent = taxRatePercent,
            IsPriceIncludingTax = isPriceIncludingTax,
            HasPriceMismatch = hasPriceMismatch,
            OriginalSalesPrice = originalUnitPrice,
            FinalSalesPrice = effectiveFinalUnitPrice,
            PreTaxAmountBeforeDiscount = effectivePreTaxAmountBeforeDiscount,
            ItemDiscountAmount = itemDiscountAmount,
            SaleDiscountAmount = saleDiscountAmount,
            TaxableAmount = effectiveTaxableAmount,
            TaxAmount = effectiveTaxAmount,
            TotalAmount = effectiveTotalAmount,
            ConfiguredBatchRuleId = configuredBatchRuleId,
            ConfiguredBatchRulePercentage = configuredBatchRulePercentage,
            ItemDiscountOverrideType = itemDiscountOverrideType,
            ItemDiscountOverrideValue = itemDiscountOverrideValue,
            HsnCode = NormalizeHsnCode(hsnCode),
        };
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    internal static SaleItem CreateService(
        Guid shopId,
        Guid serviceId,
        string lineName,
        string lineCode,
        decimal quantity,
        decimal costPrice,
        decimal salesPrice,
        decimal mrp,
        decimal taxRatePercent,
        bool isPriceIncludingTax,
        bool hasPriceMismatch,
        decimal? originalSalesPrice = null,
        decimal? finalSalesPrice = null,
        decimal? preTaxAmountBeforeDiscount = null,
        decimal itemDiscountAmount = 0m,
        decimal saleDiscountAmount = 0m,
        decimal? taxableAmount = null,
        decimal? taxAmount = null,
        decimal? totalAmount = null,
        InstantDiscountType itemDiscountOverrideType = InstantDiscountType.None,
        decimal itemDiscountOverrideValue = 0m,
        string? hsnCode = null)
#pragma warning restore IB1004
    {
        var (originalUnitPrice, effectiveFinalUnitPrice, effectivePreTaxAmountBeforeDiscount,
            effectiveTaxAmount, effectiveTaxableAmount, effectiveTotalAmount) = CalculateLineAmounts(
                quantity,
                (salesPrice, originalSalesPrice, finalSalesPrice),
                (taxRatePercent, isPriceIncludingTax),
                (itemDiscountAmount, saleDiscountAmount),
                (preTaxAmountBeforeDiscount, taxAmount, taxableAmount, totalAmount));

        return new SaleItem
        {
            ShopId = shopId,
            LineType = SaleLineType.Service,
            ItemId = null,
            InventoryBatchId = null,
            ServiceId = serviceId,
            LineName = lineName.Trim(),
            LineCode = lineCode.Trim(),
            Quantity = quantity,
            CostPrice = costPrice,
            SalesPrice = salesPrice,
            Mrp = mrp,
            TaxRatePercent = taxRatePercent,
            IsPriceIncludingTax = isPriceIncludingTax,
            HasPriceMismatch = hasPriceMismatch,
            OriginalSalesPrice = originalUnitPrice,
            FinalSalesPrice = effectiveFinalUnitPrice,
            PreTaxAmountBeforeDiscount = effectivePreTaxAmountBeforeDiscount,
            ItemDiscountAmount = itemDiscountAmount,
            SaleDiscountAmount = saleDiscountAmount,
            TaxableAmount = effectiveTaxableAmount,
            TaxAmount = effectiveTaxAmount,
            TotalAmount = effectiveTotalAmount,
            ConfiguredBatchRuleId = null,
            ConfiguredBatchRulePercentage = null,
            ItemDiscountOverrideType = itemDiscountOverrideType,
            ItemDiscountOverrideValue = itemDiscountOverrideValue,
            HsnCode = NormalizeHsnCode(hsnCode),
        };
    }

    private static (decimal Original, decimal Final, decimal PreTax, decimal Tax, decimal Taxable, decimal Total)
        CalculateLineAmounts(
            decimal quantity,
            (decimal Price, decimal? Original, decimal? Final) prices,
            (decimal Rate, bool Included) tax,
            (decimal Item, decimal Sale) discounts,
            (decimal? PreTax, decimal? Tax, decimal? Taxable, decimal? Total) amounts)
    {
        var (salesPrice, originalSalesPrice, finalSalesPrice) = prices;
        var (taxRatePercent, isPriceIncludingTax) = tax;
        var (itemDiscountAmount, saleDiscountAmount) = discounts;
        var (preTaxAmountBeforeDiscount, taxAmount, taxableAmount, totalAmount) = amounts;
        var originalUnitPrice = originalSalesPrice ?? salesPrice;
        var effectiveFinalUnitPrice = finalSalesPrice ?? originalUnitPrice;
        var effectivePreTaxAmountBeforeDiscount = preTaxAmountBeforeDiscount
            ?? CalculatePreTaxAmount(quantity, originalUnitPrice, taxRatePercent, isPriceIncludingTax);
        var effectiveTaxAmount = taxAmount
            ?? CalculateTaxAmount(
                quantity,
                effectiveFinalUnitPrice,
                taxRatePercent,
                isPriceIncludingTax,
                itemDiscountAmount,
                saleDiscountAmount);
        var effectiveTaxableAmount = taxableAmount
            ?? decimal.Round(
                effectivePreTaxAmountBeforeDiscount - itemDiscountAmount - saleDiscountAmount,
                2,
                MidpointRounding.AwayFromZero);
        var effectiveTotalAmount = totalAmount
            ?? CalculateTotalAmount(
                quantity,
                effectiveFinalUnitPrice,
                taxRatePercent,
                isPriceIncludingTax,
                itemDiscountAmount,
                saleDiscountAmount);
        return (originalUnitPrice, effectiveFinalUnitPrice, effectivePreTaxAmountBeforeDiscount,
            effectiveTaxAmount, effectiveTaxableAmount, effectiveTotalAmount);
    }

    private static string? NormalizeHsnCode(string? hsnCode) =>
        string.IsNullOrWhiteSpace(hsnCode) ? null : hsnCode.Trim();

    private static decimal CalculatePreTaxAmount(
        decimal quantity,
        decimal unitPrice,
        decimal taxRatePercent,
        bool isPriceIncludingTax)
    {
        var grossAmount = quantity * unitPrice;
        if (!isPriceIncludingTax || taxRatePercent <= 0m)
        {
            return decimal.Round(grossAmount, 2, MidpointRounding.AwayFromZero);
        }

        var taxAmount = grossAmount * taxRatePercent / (100m + taxRatePercent);
        return decimal.Round(grossAmount - taxAmount, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal CalculateTaxAmount(
        decimal quantity,
        decimal unitPrice,
        decimal taxRatePercent,
        bool isPriceIncludingTax,
        decimal itemDiscountAmount,
        decimal saleDiscountAmount)
    {
        if (taxRatePercent <= 0m)
        {
            return 0m;
        }

        var grossAmount = quantity * unitPrice;
        if (isPriceIncludingTax)
        {
            var discountedGrossAmount = decimal.Round(
                grossAmount - itemDiscountAmount - saleDiscountAmount,
                2,
                MidpointRounding.AwayFromZero);
            return decimal.Round(
                discountedGrossAmount * taxRatePercent / (100m + taxRatePercent),
                2,
                MidpointRounding.AwayFromZero);
        }

        var taxableAmount = decimal.Round(
            CalculatePreTaxAmount(quantity, unitPrice, taxRatePercent, isPriceIncludingTax) - itemDiscountAmount - saleDiscountAmount,
            2,
            MidpointRounding.AwayFromZero);
        return decimal.Round(taxableAmount * taxRatePercent / 100m, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal CalculateTotalAmount(
        decimal quantity,
        decimal unitPrice,
        decimal taxRatePercent,
        bool isPriceIncludingTax,
        decimal itemDiscountAmount,
        decimal saleDiscountAmount)
    {
        var grossAmount = decimal.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
        if (isPriceIncludingTax)
        {
            return decimal.Round(grossAmount - itemDiscountAmount - saleDiscountAmount, 2, MidpointRounding.AwayFromZero);
        }

        var taxableAmount = decimal.Round(
            CalculatePreTaxAmount(quantity, unitPrice, taxRatePercent, isPriceIncludingTax) - itemDiscountAmount - saleDiscountAmount,
            2,
            MidpointRounding.AwayFromZero);
        var taxAmount = decimal.Round(taxableAmount * taxRatePercent / 100m, 2, MidpointRounding.AwayFromZero);
        return decimal.Round(taxableAmount + taxAmount, 2, MidpointRounding.AwayFromZero);
    }
}
