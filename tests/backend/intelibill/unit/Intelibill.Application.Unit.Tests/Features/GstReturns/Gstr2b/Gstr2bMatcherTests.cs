using Intelibill.Application.Features.GstReturns.Gstr2b.Matching;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns.Gstr2b;

public sealed class Gstr2bMatcherTests
{
    private const string Supplier = "29ABCDE1234F1ZW";
    private const string OtherSupplier = "01AABCE2207R1Z5";
    private static readonly DateOnly DocumentDate = new(2026, 11, 3);
    private static readonly Gstr2bAmounts Amounts = new(500m, 90m, 0m, 0m, 0m);

    [Fact]
    public void ExactKeyUsesInclusiveToleranceAndKeepsTheActualDelta()
    {
        var line = Line("INV/0012");
        var book = Book("inv-12") with { Amounts = Amounts with { Igst = 91m } };

        var match = Assert.Single(Run([line], [book]).Matches);

        Assert.Equal(Gstr2bMatchOutcome.Matched, match.Outcome);
        Assert.Equal(Gstr2bDifference.None, match.Differences);
        Assert.Equal(1m, match.AmountDifferences.Igst);
    }

    [Fact]
    public void SimilarCreditAndDebitNotesPairIndependently()
    {
        var credit = Line("NOTE-7", Gstr2bDocumentKind.CreditNote, Gstr2bSection.Cdnr);
        var debit = Line("NOTE/07", Gstr2bDocumentKind.DebitNote, Gstr2bSection.Cdnr);
        var creditBook = Book("NOTE/07") with { DocumentKind = Gstr2bDocumentKind.CreditNote };
        var debitBook = Book("NOTE-7") with { DocumentKind = Gstr2bDocumentKind.DebitNote };

        var plan = Run([credit, debit], [debitBook, creditBook]);

        Assert.Equal(2, plan.Matches.Count);
        Assert.Contains(plan.Matches, x => x.Gstr2bLineId == credit.Id && x.SupplierBillId == creditBook.SupplierBillId);
        Assert.Contains(plan.Matches, x => x.Gstr2bLineId == debit.Id && x.SupplierBillId == debitBook.SupplierBillId);
        Assert.Equal(2, plan.Matches.Select(x => x.MatchKey).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void AmendmentSupersedesOnlyAnExactlyIdentifiedOriginal()
    {
        var original = Line("INV/0012");
        var amend = Line("INV-13", section: Gstr2bSection.B2ba, originalNumber: "INV/0012", originalDate: DocumentDate);
        var wrongOriginalDate = Line("INV-14", section: Gstr2bSection.B2ba,
            originalNumber: "INV/0012", originalDate: DocumentDate.AddDays(1));

        Assert.Equal(original.Id, Assert.Single(Run([original, amend], []).SupersededLineIds));
        Assert.Empty(Run([original, wrongOriginalDate], []).SupersededLineIds);
        var competingAmendment = Line(
            "INV-15",
            section: Gstr2bSection.B2ba,
            originalNumber: "INV/0012",
            originalDate: DocumentDate);
        Assert.Empty(Run([original, amend, competingAmendment], []).SupersededLineIds);
    }

    [Fact]
    public void DuplicateRowsNeverConsumeTheBookWithoutExplicitSelection()
    {
        var first = Line("INV/0012");
        var second = Line("INV-12");
        var book = Book("INV12");

        var unresolved = Run([first, second], [book]).Matches;
        Assert.Equal(2, unresolved.Count(x => x.Outcome == Gstr2bMatchOutcome.DuplicateIn2B));
        Assert.Single(unresolved, x => x.Outcome == Gstr2bMatchOutcome.OnlyInBooks);

        var resolved = Run([first, second], [book], [new ConfirmedPair(second.Id, book.SupplierBillId)]).Matches;
        Assert.Single(resolved, x => x.Outcome == Gstr2bMatchOutcome.DuplicateIn2B && x.Gstr2bLineId == first.Id);
        Assert.Single(resolved, x => x.IsUserConfirmed && x.Gstr2bLineId == second.Id && x.SupplierBillId == book.SupplierBillId);
    }

    [Fact]
    public void CrossGstinPairingRequiresMutualUniquenessAmongTaxableCandidates()
    {
        var line = Line("INV-12");
        var candidate = Book("INV/12") with { SupplierGstin = OtherSupplier };
        var other = Book("INV/12") with { SupplierGstin = OtherSupplier, Amounts = Amounts with { TaxableValue = 502 } };

        var unique = Run([line], [candidate, other]).Matches;
        Assert.Single(unique, x => x.Outcome == Gstr2bMatchOutcome.GstinMismatch && x.SupplierBillId == candidate.SupplierBillId);

        var ambiguous = Run([line], [candidate, other with { Amounts = Amounts }]).Matches;
        Assert.DoesNotContain(ambiguous, x => x.Outcome == Gstr2bMatchOutcome.GstinMismatch);
        Assert.Single(ambiguous, x => x.Outcome == Gstr2bMatchOutcome.OnlyIn2B);
        Assert.Equal(2, ambiguous.Count(x => x.Outcome == Gstr2bMatchOutcome.OnlyInBooks));

        var confirmed = Run([line], [candidate], [new ConfirmedPair(line.Id, candidate.SupplierBillId)]).Matches;
        var confirmedMismatch = Assert.Single(confirmed);
        Assert.True(confirmedMismatch.IsUserConfirmed);
        Assert.Equal(Gstr2bMatchOutcome.GstinMismatch, confirmedMismatch.Outcome);
    }

    [Fact]
    public void DoesNotBypassAnAmbiguousExactKeyWithACrossGstinPair()
    {
        var line = Line("INV-12");
        var firstExact = Book("INV/12");
        var secondExact = Book("INV-12");
        var crossGstin = Book("INV12") with { SupplierGstin = OtherSupplier };

        var matches = Run([line], [firstExact, secondExact, crossGstin]).Matches;

        Assert.Single(matches, record => record.Outcome == Gstr2bMatchOutcome.OnlyIn2B && record.Gstr2bLineId == line.Id);
        Assert.Equal(3, matches.Count(record => record.Outcome == Gstr2bMatchOutcome.OnlyInBooks));
    }

    [Fact]
    public void ExcludesReversalAndRejectedRowsFromBookPairing()
    {
        var rejected = Line("INV-12", availability: Gstr2bItcAvailability.Rejected);
        var reversal = Line("INV-12", availability: Gstr2bItcAvailability.Reversal);
        var book = Book("INV12");

        var result = Assert.Single(Run([rejected, reversal], [book], [new ConfirmedPair(rejected.Id, book.SupplierBillId)]).Matches);

        Assert.Equal(Gstr2bMatchOutcome.OnlyInBooks, result.Outcome);
    }

    private static Gstr2bMatchPlan Run(
        Gstr2bLine[] lines,
        Gstr2bBookDocument[] books,
        ConfirmedPair[]? confirmedPairs = null) =>
        Gstr2bMatcher.Match(lines, books, confirmedPairs ?? [], new Gstr2bMatchingOptions());

    private static Gstr2bBookDocument Book(string number) =>
        new(Guid.NewGuid(), Supplier, Gstr2bDocumentKind.Invoice, number, DocumentDate, 590m, "29", false, Amounts);

    private static Gstr2bLine Line(
        string number,
        Gstr2bDocumentKind kind = Gstr2bDocumentKind.Invoice,
        Gstr2bSection section = Gstr2bSection.B2b,
        string? originalNumber = null,
        DateOnly? originalDate = null,
        Gstr2bItcAvailability availability = Gstr2bItcAvailability.Available)
    {
        var import = Gstr2bImport.Create(
            new Gstr2bPeriodKey(Guid.NewGuid(), Supplier, new GstReturnMonth(202611)),
            1,
            Gstr2bSourceFormat.Json,
            null,
            null,
            new string('0', 64),
            "{}",
            1,
            Amounts,
            Guid.NewGuid(),
            DateTimeOffset.UnixEpoch);
        return Gstr2bLine.Create(import, new Gstr2bDocumentData(
            section, kind, Supplier, null, null, null, number, DocumentDate, originalNumber, originalDate,
            590m, "29", false, availability, null, Amounts, null, null));
    }
}
