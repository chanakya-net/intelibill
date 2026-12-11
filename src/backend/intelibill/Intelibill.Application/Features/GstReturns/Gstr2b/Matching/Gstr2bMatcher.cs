using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Matching;

public static class Gstr2bMatcher
{
#pragma warning disable CA1062 // An explicit null guard on options would change exception behavior.
    public static Gstr2bMatchPlan Match(
        IReadOnlyList<Gstr2bLine> lines,
        IReadOnlyList<Gstr2bBookDocument> books,
        IReadOnlyList<ConfirmedPair> confirmedPairs,
        Gstr2bMatchingOptions options)
    {
        var matchable = lines.Where(IsMatchable).ToArray();
        var superseded = FindSupersededLines(matchable);
        var remainingLines = matchable.Where(line => !superseded.Contains(line.Id)).ToDictionary(line => line.Id);
        var remainingBooks = books.ToDictionary(book => book.SupplierBillId);
        var duplicateKeys = remainingLines.Values.GroupBy(line => line.MatchKey!, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any())
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);
        var matches = new List<Gstr2bPlannedMatch>(remainingLines.Count + remainingBooks.Count);

        ApplyConfirmedPairs(remainingLines, remainingBooks, confirmedPairs, options, matches);
        RecordDuplicates(remainingLines, duplicateKeys, matches);
        PairByKey(remainingLines, remainingBooks, options, matches);
        PairAcrossGstin(remainingLines, remainingBooks, duplicateKeys, options, matches);
        matches.AddRange(remainingLines.Values.Select(line => WithoutBook(line, Gstr2bMatchOutcome.OnlyIn2B)));
        matches.AddRange(remainingBooks.Values.Select(book => new Gstr2bPlannedMatch(
            book.Key.ToString(), Gstr2bMatchOutcome.OnlyInBooks, null, book.SupplierBillId, Gstr2bDifference.None, default, false)));

        return new(matches, superseded);
    }
#pragma warning restore CA1062

    private static bool IsMatchable(Gstr2bLine line) =>
        line.MatchKey is not null
        && line.SupplierGstin is not null
        && line.ItcAvailability is not (Gstr2bItcAvailability.Rejected or Gstr2bItcAvailability.Reversal);

    private static HashSet<Guid> FindSupersededLines(IReadOnlyList<Gstr2bLine> lines)
    {
        var originals = lines.Where(line => line.Section is Gstr2bSection.B2b or Gstr2bSection.Cdnr)
            .ToLookup(line => OriginalReference.For(line, line.DocumentNumber, line.DocumentDate));
        var amendmentRefs = lines.Where(line => line.Section is Gstr2bSection.B2ba or Gstr2bSection.Cdnra)
            .Where(line => line.OriginalDocumentNumber is not null && line.OriginalDocumentDate.HasValue)
            .GroupBy(line => OriginalReference.For(line, line.OriginalDocumentNumber!, line.OriginalDocumentDate!.Value));

        var superseded = new HashSet<Guid>();
        foreach (var reference in amendmentRefs.Where(group => !group.Skip(1).Any()))
        {
            var candidates = originals[reference.Key].Take(2).ToArray();
            if (candidates.Length == 1)
            {
                superseded.Add(candidates[0].Id);
            }
        }

        return superseded;
    }

    private static void ApplyConfirmedPairs(
        Dictionary<Guid, Gstr2bLine> lines,
        Dictionary<Guid, Gstr2bBookDocument> books,
        IReadOnlyList<ConfirmedPair> confirmedPairs,
        Gstr2bMatchingOptions options,
        List<Gstr2bPlannedMatch> matches)
    {
        var distinctPairs = confirmedPairs.Distinct().ToArray();
        var uniqueByLine = distinctPairs.ToLookup(pair => pair.Gstr2bLineId);
        var uniqueByBook = distinctPairs.ToLookup(pair => pair.SupplierBillId);
        foreach (var pair in distinctPairs)
        {
            if (uniqueByLine[pair.Gstr2bLineId].Skip(1).Any() || uniqueByBook[pair.SupplierBillId].Skip(1).Any())
            {
                continue;
            }

            if (lines.TryGetValue(pair.Gstr2bLineId, out var line)
                && books.TryGetValue(pair.SupplierBillId, out var book)
                && line.DocumentKind == book.DocumentKind)
            {
                RecordPair(lines, books, matches, Gstr2bMatchDifferences.Pair(line, book, options, confirmed: true));
            }
        }
    }

    private static void RecordDuplicates(
        Dictionary<Guid, Gstr2bLine> lines,
        HashSet<string> duplicateKeys,
        List<Gstr2bPlannedMatch> matches)
    {
        var duplicates = lines.Values.Where(line => duplicateKeys.Contains(line.MatchKey!)).ToArray();
        foreach (var line in duplicates)
        {
            lines.Remove(line.Id);
            matches.Add(WithoutBook(line, Gstr2bMatchOutcome.DuplicateIn2B));
        }
    }

    private static void PairByKey(
        Dictionary<Guid, Gstr2bLine> lines,
        Dictionary<Guid, Gstr2bBookDocument> books,
        Gstr2bMatchingOptions options,
        List<Gstr2bPlannedMatch> matches)
    {
        var uniqueBooks = books.Values.GroupBy(book => book.Key.ToString(), StringComparer.Ordinal)
            .Where(group => !group.Skip(1).Any())
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        foreach (var line in lines.Values.ToArray())
        {
            if (uniqueBooks.TryGetValue(line.MatchKey!, out var book))
            {
                RecordPair(lines, books, matches, Gstr2bMatchDifferences.Pair(line, book, options, confirmed: false));
            }
        }
    }

    private static void PairAcrossGstin(
        Dictionary<Guid, Gstr2bLine> lines,
        Dictionary<Guid, Gstr2bBookDocument> books,
        HashSet<string> duplicateKeys,
        Gstr2bMatchingOptions options,
        List<Gstr2bPlannedMatch> matches)
    {
        // An unresolved exact-key candidate takes precedence over a possible cross-registration pair.
        var lineKeys = lines.Values.Select(line => line.MatchKey!).ToHashSet(StringComparer.Ordinal);
        var bookKeys = books.Values.Select(book => book.Key.ToString()).ToHashSet(StringComparer.Ordinal);
        var lineGroups = lines.Values.Where(line => !bookKeys.Contains(line.MatchKey!))
            .ToLookup(line => KeyWithoutGstin.From(
                Gstr2bDocumentKey.Create(line.SupplierGstin!, line.DocumentKind, line.DocumentNumber, line.DocumentDate)));
        var bookGroups = books.Values.Select(book => (Book: book, book.Key))
            .Where(entry => !duplicateKeys.Contains(entry.Key.ToString()) && !lineKeys.Contains(entry.Key.ToString()))
            .ToLookup(entry => KeyWithoutGstin.From(entry.Key), entry => entry.Book);

        foreach (var group in lineGroups)
        {
            foreach (var pair in Gstr2bGstinCandidates.Find(group, bookGroups[group.Key], options.AmountTolerance))
            {
                RecordPair(lines, books, matches, Gstr2bMatchDifferences.Pair(pair.Line, pair.Book, options, confirmed: false));
            }
        }
    }

    private static void RecordPair(
        Dictionary<Guid, Gstr2bLine> lines,
        Dictionary<Guid, Gstr2bBookDocument> books,
        List<Gstr2bPlannedMatch> matches,
        Gstr2bPlannedMatch pair)
    {
        lines.Remove(pair.Gstr2bLineId!.Value);
        books.Remove(pair.SupplierBillId!.Value);
        matches.Add(pair);
    }

    private static Gstr2bPlannedMatch WithoutBook(Gstr2bLine line, Gstr2bMatchOutcome outcome) =>
        new(line.MatchKey!, outcome, line.Id, null, Gstr2bDifference.None, default, false);

    private readonly record struct OriginalReference(string SupplierGstin, Gstr2bDocumentKind Kind, string Number, DateOnly Date)
    {
        public static OriginalReference For(Gstr2bLine line, string number, DateOnly date) =>
            new(line.SupplierGstin!, line.DocumentKind, Gstr2bDocumentKey.NormalizeNumber(number), date);
    }

    private readonly record struct KeyWithoutGstin(string Kind, string Number, int FiscalYearStart)
    {
        public static KeyWithoutGstin From(Gstr2bDocumentKey key) => new(key.Kind, key.NumberKey, key.FiscalYearStart);
    }
}
