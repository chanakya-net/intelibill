namespace Intelibill.Application.Features.GstReturns.Gstr1;

/// <summary>
/// Statutory B2CL (interstate B2C large invoice) invoice-value threshold by document date.
/// Notification No. 02/2024-CT lowered the threshold from ₹2,50,000 to ₹1,00,000 effective 2024-08-01.
/// The threshold is strict: an invoice qualifies only when its value is strictly greater than the limit.
/// </summary>
public static class B2clThreshold
{
    public static readonly DateOnly LoweredEffectiveDate = new(2024, 8, 1);
    public const decimal PreAugust2024Limit = 250_000m;
    public const decimal CurrentLimit = 100_000m;

    public static decimal ThresholdOn(DateOnly documentDate) =>
        documentDate >= LoweredEffectiveDate ? CurrentLimit : PreAugust2024Limit;

    public static bool IsLarge(DateOnly documentDate, decimal invoiceValue) =>
        invoiceValue > ThresholdOn(documentDate);
}
