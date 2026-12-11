using Intelibill.Domain.Entities;
using static Intelibill.Application.Features.GstReturns.Gstr2b.Matching.Gstr2bMatchDifferences;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Matching;

internal static class Gstr2bGstinCandidates
{
    public static IEnumerable<(Gstr2bLine Line, Gstr2bBookDocument Book)> Find(
        IEnumerable<Gstr2bLine> lines,
        IEnumerable<Gstr2bBookDocument> books,
        decimal tolerance)
    {
        if (!books.Any())
        {
            yield break;
        }

        var lineIndex = new TaxableIndex<Gstr2bLine>(lines, line => line.SupplierGstin!, line => Rounded(line.TaxableValue));
        var bookIndex = new TaxableIndex<Gstr2bBookDocument>(
            books,
            book => book.Key.SupplierGstin,
            book => Rounded(book.Amounts.TaxableValue));

        foreach (var line in lineIndex.Entries)
        {
            var book = bookIndex.UniqueOtherSupplier(line.Gstin, line.Amount, tolerance);
            if (book is not null
                && lineIndex.UniqueOtherSupplier(book.Gstin, book.Amount, tolerance)?.Document.Id == line.Document.Id)
            {
                yield return (line.Document, book.Document);
            }
        }
    }

    private sealed class TaxableIndex<T>(IEnumerable<T> documents, Func<T, string> gstin, Func<T, decimal> amount)
    {
        public Entry<T>[] Entries { get; } =
            documents.Select(document => (Document: document, Gstin: gstin(document), Amount: amount(document)))
                .OrderBy(entry => entry.Amount)
                .Select((entry, index) => new Entry<T>(entry.Document, entry.Gstin, entry.Amount, index))
                .ToArray();

        private Dictionary<string, AmountRange<T>>? byGstin;
        private AmountRange<T>? all;

        public Entry<T>? UniqueOtherSupplier(string supplier, decimal taxable, decimal tolerance)
        {
            all ??= new AmountRange<T>(Entries);
            byGstin ??= Entries.GroupBy(entry => entry.Gstin, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => new AmountRange<T>(group.ToArray()), StringComparer.Ordinal);
            var lower = taxable - tolerance;
            var upper = taxable + tolerance;
            var inclusive = all.Summarize(lower, upper);
            var sameSupplier = byGstin.TryGetValue(supplier, out var own) ? own.Summarize(lower, upper) : default;

            // When subtraction leaves one eligible row, the difference in index sums identifies it directly.
            return inclusive.Count - sameSupplier.Count == 1
                ? Entries[(int)(inclusive.IndexSum - sameSupplier.IndexSum)]
                : null;
        }
    }

    private sealed class AmountRange<T>(Entry<T>[] entries)
    {
        private readonly long[] prefixIndexSum = IndexSums(entries);

        public (int Count, long IndexSum) Summarize(decimal lower, decimal upper)
        {
            var start = Boundary(lower, includeEqual: false);
            var end = Boundary(upper, includeEqual: true);
            return (end - start, prefixIndexSum[end] - prefixIndexSum[start]);
        }

        private int Boundary(decimal target, bool includeEqual)
        {
            var start = 0;
            var end = entries.Length;
            while (start < end)
            {
                var middle = start + (end - start) / 2;
                if (entries[middle].Amount < target || includeEqual && entries[middle].Amount == target)
                {
                    start = middle + 1;
                }
                else
                {
                    end = middle;
                }
            }

            return start;
        }

        private static long[] IndexSums(Entry<T>[] sortedEntries)
        {
            var sums = new long[sortedEntries.Length + 1];
            for (var index = 0; index < sortedEntries.Length; index++)
            {
                sums[index + 1] = sums[index] + sortedEntries[index].Index;
            }

            return sums;
        }
    }

    private sealed record Entry<T>(T Document, string Gstin, decimal Amount, int Index);
}
