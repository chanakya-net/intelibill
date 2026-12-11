using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Services;

public enum SalesGstMode
{
    Undeclared,
    NoGst,
    Composition,
    Regular
}

internal static class SalesGstPolicy
{
    public static SalesGstMode From(TaxRegime regime) => regime switch
    {
        TaxRegime.Unregistered => SalesGstMode.NoGst,
        TaxRegime.Composition => SalesGstMode.Composition,
        TaxRegime.Regular => SalesGstMode.Regular,
        _ => SalesGstMode.Undeclared,
    };

    public static SalePricingLineCalculationRequest Apply(SalesGstMode mode, SalePricingLineCalculationRequest line) =>
        mode == SalesGstMode.NoGst ? line with { TaxRatePercent = 0m, IsPriceIncludingTax = false } : line;
}
