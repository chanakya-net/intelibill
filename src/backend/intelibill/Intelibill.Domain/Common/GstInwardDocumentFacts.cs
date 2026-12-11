using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Common;

internal static class GstInwardDocumentFacts
{
    internal static string? TrimOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static DateOnly FiscalYearStart(DateOnly date) =>
        new(date.Month < 4 ? date.Year - 1 : date.Year, 4, 1);

    internal static bool IsDocumentNumber(string? number) =>
        TrimOptional(number) is { Length: <= SupplierDocumentNumber.MaxLength } normalized
        && SupplierDocumentNumber.Normalize(normalized).Length > 0;

    internal static bool IsSelfInvoiceValid(bool reverseCharge, string? number, DateOnly? date, DateOnly bookingDate)
    {
        var normalized = TrimOptional(number);
        if (!reverseCharge)
        {
            return normalized is null && date is null;
        }

        return (normalized is null || IsDocumentNumber(normalized))
            && (date is null || (date.GetValueOrDefault().Year > 1 && date <= bookingDate));
    }

    internal static bool IsRecipientProfileValid(TaxRegime regime, string? gstin, string? stateCode)
    {
        if (!Enum.IsDefined(regime) || !GstStateCodes.IsKnown(stateCode))
        {
            return false;
        }

        var normalized = Gstin.Normalize(gstin);
        return normalized is null
            ? regime is not (TaxRegime.Regular or TaxRegime.Composition)
            : Gstin.IsValid(normalized) && Gstin.StateCodeOf(normalized) == stateCode?.Trim();
    }

    internal static bool IsMoney(decimal value) =>
        value is >= 0m and <= SupplierBill.MaxAmount && decimal.Round(value, 2) == value;

    internal static bool IsRateValid(decimal gstRate, decimal cessRate) =>
        gstRate is 0m or 0.1m or 0.25m or 1.5m or 3m or 5m or 12m or 18m or 28m or 40m
        && cessRate is >= 0m and <= 999.99m
        && decimal.Round(cessRate, 2) == cessRate;

    internal static bool IsSupplierTaxAllowed(SupplierRegistrationType supplierType, bool reverseCharge) =>
        supplierType is SupplierRegistrationType.Regular || reverseCharge;

    internal static bool HasValidTaxComponents(
        GstSupplyClass supplyClass,
        bool interstate,
        decimal gstRate,
        decimal cessRate,
        GstInwardTaxAmounts tax)
    {
        if (!IsMoney(tax.Igst) || !IsMoney(tax.Cgst) || !IsMoney(tax.SgstUtgst) || !IsMoney(tax.Cess))
        {
            return false;
        }

        if (supplyClass is not GstSupplyClass.Taxable)
        {
            return gstRate == 0m && cessRate == 0m && tax.Total == 0m;
        }

        if ((gstRate == 0m && tax.GstTotal != 0m) || (cessRate == 0m && tax.Cess != 0m))
        {
            return false;
        }

        return interstate
            ? tax.Cgst == 0m && tax.SgstUtgst == 0m
            : tax.Igst == 0m && tax.Cgst >= tax.SgstUtgst && tax.Cgst - tax.SgstUtgst <= 0.01m;
    }

    internal static bool IsTaxWithinTolerance(
        decimal taxableValue,
        decimal gstRate,
        decimal cessRate,
        GstInwardTaxAmounts tax)
    {
        var expectedGst = decimal.Round(taxableValue * gstRate / 100m, 2, MidpointRounding.AwayFromZero);
        var expectedCess = decimal.Round(taxableValue * cessRate / 100m, 2, MidpointRounding.AwayFromZero);
        return Math.Abs(tax.GstTotal - expectedGst) <= 1m && Math.Abs(tax.Cess - expectedCess) <= 1m;
    }

    internal static ItcEligibility ResolveItcEligibility(
        TaxRegime recipientRegime,
        SupplierRegistrationType supplierType,
        bool reverseCharge,
        ItcEligibility requested) =>
        recipientRegime is TaxRegime.Regular && IsSupplierTaxAllowed(supplierType, reverseCharge)
            ? requested
            : ItcEligibility.IneligibleOther;
}
