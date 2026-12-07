using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

internal static class Gstr3bPortalRows
{
    internal sealed record PortalItc(
        Gstr3bAmounts? ImportGoods, Gstr3bAmounts? ReverseCharge, Gstr3bAmounts? Isd, Gstr3bAmounts? Ordinary,
        Gstr3bAmounts? Reversal, Gstr3bAmounts? Ineligible, Gstr3bAmounts? Net);

    internal static Gstr3bAmounts? ReverseChargeLiability(Gstr2bAutoPopulatedTotals? portal) =>
        Read(portal, bucket => IsDomestic(bucket.Section) && bucket.ReverseCharge
            && bucket.Availability is Gstr2bItcAvailability.Available or Gstr2bItcAvailability.NotAvailable, IsDomestic);

    internal static PortalItc Itc(Gstr2bAutoPopulatedTotals? portal)
    {
        var import = Tax(portal, bucket => Available(bucket) && IsImport(bucket.Section), IsImport);
        var rcm = Tax(portal, bucket => Available(bucket) && IsDomestic(bucket.Section) && bucket.ReverseCharge, IsDomestic);
        var isd = Tax(portal, bucket => Available(bucket) && IsIsd(bucket.Section), IsIsd);
        var other = Tax(portal, bucket => Available(bucket) && IsDomestic(bucket.Section) && !bucket.ReverseCharge, IsDomestic);
        var reversal = Tax(portal, bucket => bucket.Availability == Gstr2bItcAvailability.Reversal, _ => true);
        var ineligible = Tax(portal, bucket => bucket.Availability == Gstr2bItcAvailability.NotAvailable, _ => true);
        return new(import, rcm, isd, other, reversal, ineligible, import + rcm + isd + other - reversal);
    }

    private static Gstr3bAmounts? Tax(
        Gstr2bAutoPopulatedTotals? portal, Func<Gstr2bAutoPopulatedBucket, bool> predicate, Func<Gstr2bSection, bool> sections) =>
        Read(portal, predicate, sections) is { } amount ? Gstr3bWorksheetBuilder.TaxOnly(amount) : null;

    private static Gstr3bAmounts? Read(
        Gstr2bAutoPopulatedTotals? portal, Func<Gstr2bAutoPopulatedBucket, bool> predicate, Func<Gstr2bSection, bool> sections)
    {
        if (portal is null || portal.AmendmentsNeedingPortalSummary.Any(sections))
        {
            return null;
        }

        return Gstr3bWorksheetBuilder.Sum(portal.Buckets.Where(predicate).Select(bucket =>
        {
            var amount = bucket.Amounts;
            return new Gstr3bAmounts(amount.TaxableValue, amount.Igst, amount.Cgst, amount.Sgst, amount.Cess);
        }));
    }

    private static bool Available(Gstr2bAutoPopulatedBucket bucket) => bucket.Availability == Gstr2bItcAvailability.Available;
    private static bool IsImport(Gstr2bSection section) => section is Gstr2bSection.Impg or Gstr2bSection.ImpgSez;
    private static bool IsIsd(Gstr2bSection section) => section is Gstr2bSection.Isd or Gstr2bSection.Isda;
    internal static bool IsDomestic(Gstr2bSection section) =>
        section is Gstr2bSection.B2b or Gstr2bSection.B2ba or Gstr2bSection.Cdnr or Gstr2bSection.Cdnra;
}
