using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Shops.GstApproval;

public static class SalesGstPricePolicyCalculator
{
    public readonly record struct EffectivePricing(
        decimal SalesPrice,
        bool TaxIncluded,
        decimal CustomerFinalPrice);

    public static EffectivePricing Resolve(
        decimal currentSellingPrice,
        decimal taxRatePercent,
        GstCataloguePricePolicy pricePolicy,
        decimal? overrideSellingPrice = null)
    {
        var basePrice = decimal.Round(overrideSellingPrice ?? currentSellingPrice, 2, MidpointRounding.AwayFromZero);
        if (taxRatePercent <= 0m)
        {
            return new EffectivePricing(basePrice, TaxIncluded: false, CustomerFinalPrice: basePrice);
        }

        if (pricePolicy == GstCataloguePricePolicy.KeepSellingPrice)
        {
            return new EffectivePricing(basePrice, TaxIncluded: true, CustomerFinalPrice: basePrice);
        }

        var customerTotal = decimal.Round(
            basePrice * (1m + (taxRatePercent / 100m)),
            2,
            MidpointRounding.AwayFromZero);
        return new EffectivePricing(basePrice, TaxIncluded: false, CustomerFinalPrice: customerTotal);
    }
}
