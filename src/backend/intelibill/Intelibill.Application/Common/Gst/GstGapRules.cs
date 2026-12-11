using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Common.Gst;

/// <summary>Shared GST catalogue gap predicates for items and services.</summary>
internal static class GstGapRules
{
    public static async Task<int?> ResolveMinimumHsnDigitsAsync(
        Shop? shop,
        IGstFilingProfileReader filingProfileReader,
        IBusinessClock businessClock,
        CancellationToken cancellationToken)
    {
        if (shop is null || shop.TaxRegime != TaxRegime.Regular)
        {
            return null;
        }

        var today = businessClock.Today(shop.BusinessTimeZoneId);
        var profile = await filingProfileReader.InForceOnAsync(shop.Id, today, cancellationToken);
        return HsnDigitRule.MinimumDigits(profile?.TurnoverBand, shop.EInvoiceStatus);
    }

    public static bool HasMissingHsn(bool isActive, GstSupplyClass supplyClass, string? hsnCode) =>
        isActive
        && supplyClass != GstSupplyClass.NonGst
        && HsnCode.Normalize(hsnCode) is null;

    public static bool HasShortHsn(bool isActive, GstSupplyClass supplyClass, string? hsnCode, int minimumDigits) =>
        isActive
        && supplyClass != GstSupplyClass.NonGst
        && HsnCode.Normalize(hsnCode) is { } normalized
        && !HsnCode.HasAtLeastDigits(normalized, minimumDigits);

    public static bool HasClassRequired(bool isActive, GstSupplyClass supplyClass, bool hasZeroTaxRate) =>
        isActive
        && supplyClass == GstSupplyClass.Taxable
        && hasZeroTaxRate;

    public static bool Matches(
        GstCatalogueGap gap,
        bool isActive,
        GstSupplyClass supplyClass,
        string? hsnCode,
        bool hasZeroTaxRate,
        int minimumDigits) =>
        gap switch
        {
            GstCatalogueGap.MissingHsn => HasMissingHsn(isActive, supplyClass, hsnCode),
            GstCatalogueGap.ShortHsn => HasShortHsn(isActive, supplyClass, hsnCode, minimumDigits),
            GstCatalogueGap.ClassRequired => HasClassRequired(isActive, supplyClass, hasZeroTaxRate),
            _ => false,
        };
}
