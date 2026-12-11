using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Matching;

internal static class Gstr2bMatchDifferences
{
    public static Gstr2bPlannedMatch Pair(
        Gstr2bLine line,
        Gstr2bBookDocument book,
        Gstr2bMatchingOptions options,
        bool confirmed)
    {
        var delta = new Gstr2bAmounts(
            Difference(book.Amounts.TaxableValue, line.TaxableValue),
            Difference(book.Amounts.Igst, line.Igst),
            Difference(book.Amounts.Cgst, line.Cgst),
            Difference(book.Amounts.Sgst, line.Sgst),
            Difference(book.Amounts.Cess, line.Cess));
        var differences = CompareFields(line, book, delta, options);
        var outcome = !string.Equals(line.SupplierGstin, book.Key.SupplierGstin, StringComparison.Ordinal)
            ? Gstr2bMatchOutcome.GstinMismatch
            : differences == Gstr2bDifference.None
                ? Gstr2bMatchOutcome.Matched
                : Gstr2bMatchOutcome.MatchedWithDifference;

        return new(line.MatchKey!, outcome, line.Id, book.SupplierBillId, differences, delta, confirmed);
    }

    public static decimal Rounded(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static decimal Difference(decimal books, decimal statement) => Rounded(books) - Rounded(statement);

    private static Gstr2bDifference CompareFields(
        Gstr2bLine line,
        Gstr2bBookDocument book,
        Gstr2bAmounts delta,
        Gstr2bMatchingOptions options)
    {
        var tolerance = options.AmountTolerance;
        var flags = OverTolerance(delta.TaxableValue, tolerance, Gstr2bDifference.Taxable)
            | OverTolerance(delta.Igst, tolerance, Gstr2bDifference.Igst)
            | OverTolerance(delta.Cgst, tolerance, Gstr2bDifference.Cgst)
            | OverTolerance(delta.Sgst, tolerance, Gstr2bDifference.Sgst)
            | OverTolerance(delta.Cess, tolerance, Gstr2bDifference.Cess)
            | OverTolerance(Difference(book.DocumentValue, line.DocumentValue), tolerance, Gstr2bDifference.DocumentValue);

        if (Math.Abs(book.DocumentDate.DayNumber - line.DocumentDate.DayNumber) > options.DateToleranceDays)
        {
            flags |= Gstr2bDifference.Date;
        }

        if (!string.Equals(line.PlaceOfSupplyStateCode, book.PlaceOfSupplyStateCode, StringComparison.Ordinal))
        {
            flags |= Gstr2bDifference.PlaceOfSupply;
        }

        if (line.ReverseCharge != book.ReverseCharge)
        {
            flags |= Gstr2bDifference.ReverseCharge;
        }

        return flags;
    }

    private static Gstr2bDifference OverTolerance(decimal difference, decimal tolerance, Gstr2bDifference flag) =>
        Math.Abs(difference) > tolerance ? flag : Gstr2bDifference.None;
}
