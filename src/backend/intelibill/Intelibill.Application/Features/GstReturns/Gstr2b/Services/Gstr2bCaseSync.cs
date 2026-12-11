using ErrorOr;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.GstReturns.Gstr2b.Matching;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Services;

public sealed class Gstr2bCaseSync(IGstr2bRepository repository)
{
    internal async Task<IReadOnlyList<Gstr2bRestoredPair>> RestorePairsAsync(
        Gstr2bPeriodKey key,
        IReadOnlyList<Gstr2bMatchCase> cases,
        IReadOnlyDictionary<Guid, Gstr2bLine> lines,
        HashSet<Guid> liveBooks,
        CancellationToken ct)
    {
        var linked = cases.Where(item => item.IsCurrent && item.LinkedGstr2bLineId.HasValue
            && item.LinkedSupplierBillId is { } bill && liveBooks.Contains(bill)).OrderBy(item => item.Id).ToArray();
        if (linked.Length == 0)
        {
            return [];
        }

        var verified = linked.Where(item => lines.TryGetValue(item.LinkedGstr2bLineId.GetValueOrDefault(), out var line)
            && item.LinkedEvidenceHash == Gstr2bEvidence.Of(line)).ToDictionary(item => item.Id);
        var needingAudit = linked.Where(item => !verified.ContainsKey(item.Id)).Select(item => item.Id).ToArray();
        var audited = await ReadAuditedSelectionsAsync(key, needingAudit, lines, ct);
        var byEvidence = lines.Values.Where(line => line.MatchKey is not null).ToLookup(Gstr2bEvidence.Of);
        var takenLines = new HashSet<Guid>();
        var takenBooks = new HashSet<Guid>();
        var restored = new List<Gstr2bRestoredPair>();
        foreach (var item in linked)
        {
            var bill = item.LinkedSupplierBillId.GetValueOrDefault();
            var reviewed = audited.GetValueOrDefault(item.Id);
            var selected = verified.ContainsKey(item.Id)
                ? lines[item.LinkedGstr2bLineId.GetValueOrDefault()]
                : FindReplacement(reviewed, lines, byEvidence);
            if (selected is null || takenLines.Contains(selected.Id) || !takenBooks.Add(bill))
            {
                continue;
            }

            takenLines.Add(selected.Id);
            restored.Add(new Gstr2bRestoredPair(item, new ConfirmedPair(selected.Id, bill)));
        }

        return restored;
    }

    private async Task<Dictionary<Guid, Gstr2bLine>> ReadAuditedSelectionsAsync(
        Gstr2bPeriodKey key, Guid[] caseIds, IReadOnlyDictionary<Guid, Gstr2bLine> current, CancellationToken ct)
    {
        // Older case links could already have moved to a different line. The event retains the reviewer's choice.
        var events = await repository.ListConfirmedSelectionsAsync(key, caseIds, ct);
        var choices = events.GroupBy(entry => entry.CaseId).Where(group => !group.Skip(1).Any())
            .Select(group => group.First()).ToArray();
        var earlierIds = choices.Select(choice => choice.LineId).Where(id => !current.ContainsKey(id)).Distinct().ToArray();
        var earlier = (await repository.ListHistoricalLinesByIdsAsync(key, earlierIds, ct)).ToDictionary(line => line.Id);
        var result = new Dictionary<Guid, Gstr2bLine>();
        foreach (var choice in choices)
        {
            if ((current.GetValueOrDefault(choice.LineId) ?? earlier.GetValueOrDefault(choice.LineId)) is { } line)
            {
                result.Add(choice.CaseId, line);
            }
        }

        return result;
    }

    private static Gstr2bLine? FindReplacement(
        Gstr2bLine? previous, IReadOnlyDictionary<Guid, Gstr2bLine> current, ILookup<string, Gstr2bLine> byEvidence)
    {
        if (previous is null)
        {
            return null;
        }

        if (current.TryGetValue(previous.Id, out var selected))
        {
            return selected;
        }

        var candidates = byEvidence[Gstr2bEvidence.Of(previous)].Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    internal ErrorOr<Success> Apply(
        Gstr2bPeriodKey key,
        IReadOnlyList<Gstr2bMatchCase> cases,
        IReadOnlyList<Gstr2bMatch> matches,
        (IReadOnlyDictionary<Guid, Gstr2bLine> Lines, IReadOnlyDictionary<Guid, Gstr2bBookCandidate> Books) records,
        IReadOnlyList<Gstr2bRestoredPair> confirmed,
        (Guid Actor, DateTimeOffset Now) audit)
    {
        var (lines, books) = records;
        var (actor, now) = audit;

        var byKey = cases.ToDictionary(item => item.MatchKey, StringComparer.Ordinal);
        var restored = confirmed.ToDictionary(pair => pair.Case.Id);
        var active = matches.GroupBy(match => match.MatchKey, StringComparer.Ordinal).ToArray();
        var write = new CaseSyncContext(key, lines, books, restored, actor, now);
        foreach (var group in active)
        {
            var updated = ApplyGroup(byKey.GetValueOrDefault(group.Key), group.ToArray(), write);
            if (updated.IsError)
            {
                return updated.Errors;
            }
        }

        var seen = active.Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var prior in cases.Where(prior => !seen.Contains(prior.MatchKey)))
        {
            prior.SetCurrent(false);
        }

        return Result.Success;
    }

    private ErrorOr<Success> ApplyGroup(Gstr2bMatchCase? item, Gstr2bMatch[] group, CaseSyncContext write)
    {
        var match = group.OrderByDescending(candidate => candidate.IsUserConfirmed)
            .ThenBy(candidate => Priority(candidate.Outcome))
            .ThenBy(candidate => candidate.Gstr2bLineId)
            .First();
        if (item is null && match.Outcome == Gstr2bMatchOutcome.Matched)
        {
            return Result.Success;
        }

        var evidence = GroupEvidence(group, write.Lines);
        if (item is null)
        {
            item = Gstr2bMatchCase.Open(
                write.Key,
                match.MatchKey,
                match.Outcome,
                (match.Gstr2bLineId, match.SupplierBillId),
                ReadSupplier(match, write),
                (write.Actor, write.Now));
            item.SetEvidenceHash(evidence);
            repository.AddCase(item);
            return Result.Success;
        }

        var prior = item.Status;
        var previouslyCurrent = item.IsCurrent;
        item.SetCurrent(true);
        item.Refresh(match.Gstr2bLineId, match.SupplierBillId, match.Outcome);
        if (write.Restored.TryGetValue(item.Id, out var restored) && match.IsUserConfirmed)
        {
            var line = write.Lines[restored.Link.Gstr2bLineId];
            item.RefreshLinkedLine(line.Id, Gstr2bEvidence.Of(line));
        }
        else if (prior == Gstr2bCaseStatus.Resolved
            && item.Resolution is not (Gstr2bCaseAction.MarkIneligible or Gstr2bCaseAction.Defer)
            && (item.LinkedGstr2bLineId.HasValue || !previouslyCurrent || item.EvidenceHash != evidence))
        {
            var reopened = item.Reopen(match.Outcome, write.Now);
            if (reopened.IsError)
            {
                return reopened.Errors;
            }

            AddEvent(item, Gstr2bCaseAction.Reopened, prior, write);
        }

        item.SetEvidenceHash(evidence);
        if (item.Status != Gstr2bCaseStatus.Open || match.Outcome != Gstr2bMatchOutcome.Matched)
        {
            return Result.Success;
        }

        var resolved = item.AutoResolve(match.Outcome, write.Actor, write.Now);
        if (resolved.IsError)
        {
            return resolved.Errors;
        }

        AddEvent(item, Gstr2bCaseAction.AutoResolved, Gstr2bCaseStatus.Open, write);
        return Result.Success;
    }

    private void AddEvent(Gstr2bMatchCase item, Gstr2bCaseAction action, Gstr2bCaseStatus from, CaseSyncContext write) =>
        repository.AddCaseEvent(Gstr2bMatchCaseEvent.Record(item, (action, from), (write.Actor, null), null, null, write.Now));

    private static string? ReadSupplier(Gstr2bMatch match, CaseSyncContext write) =>
        (match.Gstr2bLineId is { } line ? write.Lines.GetValueOrDefault(line)?.SupplierGstin : null)
        ?? (match.SupplierBillId is { } bill ? write.Books.GetValueOrDefault(bill)?.SupplierGstin : null);

    private static int Priority(Gstr2bMatchOutcome outcome) => outcome switch
    {
        Gstr2bMatchOutcome.DuplicateIn2B => 0,
        Gstr2bMatchOutcome.GstinMismatch => 1,
        Gstr2bMatchOutcome.MatchedWithDifference => 2,
        Gstr2bMatchOutcome.OnlyIn2B => 3,
        Gstr2bMatchOutcome.OnlyInBooks => 4,
        _ => 5,
    };

    private static string GroupEvidence(IEnumerable<Gstr2bMatch> matches, IReadOnlyDictionary<Guid, Gstr2bLine> lines) =>
        FinancialOperationHasher.Compute(matches.Select(match => new
        {
            match.Outcome,
            match.SupplierBillId,
            Portal = match.Gstr2bLineId is { } id ? Gstr2bEvidence.Of(lines[id]) : null,
        }).OrderBy(match => match.Outcome).ThenBy(match => match.SupplierBillId).ThenBy(match => match.Portal, StringComparer.Ordinal));

    private sealed record CaseSyncContext(
        Gstr2bPeriodKey Key,
        IReadOnlyDictionary<Guid, Gstr2bLine> Lines,
        IReadOnlyDictionary<Guid, Gstr2bBookCandidate> Books,
        IReadOnlyDictionary<Guid, Gstr2bRestoredPair> Restored,
        Guid Actor,
        DateTimeOffset Now);
}

internal sealed record Gstr2bRestoredPair(Gstr2bMatchCase Case, ConfirmedPair Link);
