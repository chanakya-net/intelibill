using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.GstReturns.Gstr2b.Matching;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Services;

public sealed class Gstr2bPeriodSynchronizer(
    IGstr2bRepository repository,
    Gstr2bCaseSync caseSync,
    IOptions<Gstr2bMatchingOptions> options)
{
    internal const int MaxDocuments = 20_000;
    internal const int MaxMatches = 2 * MaxDocuments;

    internal async Task<ErrorOr<Success>> SynchronizeAsync(
        Gstr2bImport current, IReadOnlyList<Gstr2bLine> lines, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        var candidates = await repository.ListBookCandidatesAsync(current.Key, MaxDocuments + 1, ct);
        if (candidates.Count > MaxDocuments)
        {
            return Errors.Gstr2b.BooksLimitExceeded;
        }

        var cases = await repository.ListCasesForUpdateAsync(current.Key, MaxMatches + 1, ct);
        if (cases.Count > MaxMatches)
        {
            return Errors.Gstr2b.BooksLimitExceeded;
        }

        var books = candidates.Select(ToBookDocument).ToArray();
        var lineById = lines.ToDictionary(line => line.Id);
        var liveBooks = candidates.Select(candidate => candidate.SupplierBillId).ToHashSet();
        var pairs = await caseSync.RestorePairsAsync(current.Key, cases, lineById, liveBooks, ct);
        var plan = Gstr2bMatcher.Match(lines, books, pairs.Select(pair => pair.Link).ToArray(), options.Value);
        var confirmedKeys = pairs.ToDictionary(pair => pair.Link.Gstr2bLineId, pair => pair.Case.MatchKey);
        var matches = plan.Matches.Select(match => Gstr2bMatch.Create(
            current,
            MatchKey(match, confirmedKeys),
            match.Outcome,
            match.Gstr2bLineId,
            match.SupplierBillId,
            match.Differences,
            match.AmountDifferences,
            match.IsUserConfirmed)).ToArray();

        var staged = caseSync.Apply(
            current.Key, cases, matches, lineById, candidates.ToDictionary(book => book.SupplierBillId), pairs, actor, now);
        if (staged.IsError)
        {
            return staged.Errors;
        }

        current.MarkMatched(now);
        await repository.ReplaceMatchesAsync(current.Key, current.Id, matches, ct);
        return Result.Success;
    }

    private static string MatchKey(Gstr2bPlannedMatch match, Dictionary<Guid, string> confirmedKeys) =>
        match.IsUserConfirmed && match.Gstr2bLineId is { } id && confirmedKeys.TryGetValue(id, out var key)
            ? key
            : match.MatchKey;

    internal static Gstr2bBookDocument ToBookDocument(Gstr2bBookCandidate book) =>
        new(book.SupplierBillId, book.SupplierGstin, book.DocumentKind, book.DocumentNumber, book.DocumentDate,
            book.DocumentValue, book.PlaceOfSupplyStateCode, book.ReverseCharge, book.Amounts);
}
