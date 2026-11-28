using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Explains the shop's agreement with the same evaluation the status reads use, and finds the earliest future
/// instant at which basis, state or term change. Restrictions are reported beside the agreement, never folded in.
/// </summary>
public static class AgreementBasis
{
    private const int MaxCandidates = 24;
    private static readonly string[] Trading = ["Active", "Grace"];

    public static bool AllowsTrading(SubscriptionTermStatusV1? status) => status is not null && Trading.Contains(status.State);

    public static AgreementBasisV1 Project(SubscriptionTermStatusV1? status, NextChangeV1? next)
    {
        if (status is null)
            return new("PendingActivation", null, "Missing", null, BillingCalendar.Zone, null, null, null, null, "Computed", null,
                next, null);
        var revision = new SubscriptionRevisionV1(status.Basis?.ToLowerInvariant() ?? "coverage-term", status.TermId,
            status.Cancellation?.ChangeId, status.Cancellation?.Version);
        return new(status.State, status.Basis, status.EvidenceState, status.TermId, status.TimeZone, status.StartsAt,
            status.PaidThrough, status.GraceEndsAt, status.AccessEndsAt, "Computed", revision, next, status.Commercial);
    }

    /// <summary>Future boundaries named by the retained facts and the evaluated term, nearest first.</summary>
    public static DateTimeOffset[] Candidates(ShopCoverage? coverage, SubscriptionTermStatusV1? now,
        IEnumerable<DateTimeOffset> restrictionStarts, DateTimeOffset at)
    {
        var rows = new[] { coverage?.Term }.Concat(coverage?.Grants ?? []).Concat(coverage?.PaidPredecessors ?? [])
            .OfType<TermFactsRow>();
        var instants = rows.SelectMany(row => new DateTimeOffset?[] { row.StartsAt, row.EndsAt, row.HandoffEndsAt,
                row.Trial?.ExtendedEndsAt, row.RefundBoundary?.PaidThrough, row.RefundBoundary?.AccessEndsAt })
            .Concat([coverage?.ConvertedPaidStartsAt, now?.PaidThrough, now?.GraceEndsAt, now?.AccessEndsAt, now?.NextDeadline])
            .OfType<DateTimeOffset>().Concat(restrictionStarts);
        return [.. instants.Where(instant => instant > at).Distinct().Order().Take(MaxCandidates)];
    }

    /// <summary>The first candidate whose evaluation differs from now, with every cause that coincides there.</summary>
    public static (DateTimeOffset At, string[] Causes)? FirstChange(ShopCoverage? coverage, SubscriptionTermStatusV1? now,
        IReadOnlyCollection<DateTimeOffset> restrictionStarts, DateTimeOffset[] candidates)
    {
        foreach (var instant in candidates)
        {
            var later = SubscriptionStatusProjection.Choose(coverage, instant, commercial: false);
            var causes = new List<string>();
            if (Key(later) != Key(now)) causes.Add(Cause(now, later));
            if (restrictionStarts.Contains(instant)) causes.Add("RestrictionTakesEffect");
            if (causes.Count > 0) return (instant, [.. causes]);
        }
        return null;
    }

    private static (string?, string?, Guid?) Key(SubscriptionTermStatusV1? status) => (status?.State, status?.Basis, status?.TermId);

    private static string Cause(SubscriptionTermStatusV1? now, SubscriptionTermStatusV1? later) => (now, later) switch
    {
        ({ State: "Scheduled" }, _) => "TermStarts",
        (null, _) => "TermStarts",
        ({ Basis: var before }, { Basis: var after }) when before != after => after + "CoverageStarts",
        ({ State: "Active", Basis: "Paid" }, { State: "Grace" }) => "PaidThroughEnds",
        ({ State: "Grace" }, _) => "GraceEnds",
        ({ State: "Active", Basis: "Trial" }, _) => "TrialEnds",
        ({ State: "Active", Basis: "Complimentary" }, _) => "GrantEnds",
        (_, { TermId: var next }) when next != now.TermId => "TermChanges",
        _ => "AgreementChanges",
    };
}
