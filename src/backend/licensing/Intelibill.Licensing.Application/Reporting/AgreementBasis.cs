using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Explains the shop's agreement with the same evaluation the status reads use, and finds the earliest future
/// instant at which basis, state or term change. Restrictions are reported beside the agreement, never folded into it.
/// </summary>
public static class AgreementBasis
{
    private static readonly string[] Trading = ["Active", "Grace"];

    public static bool AllowsTrading(SubscriptionTermStatusV1? status) => status is not null && Trading.Contains(status.State);

    public static AgreementBasisV1 Project(SubscriptionTermStatusV1? status, NextChangeV1? next)
    {
        if (status is null)
        {
            return new("PendingActivation", null, "Missing", null, BillingCalendar.Zone, null, null, null, null, "Computed", null,
                next, null);
        }

        var revision = new SubscriptionRevisionV1(status.Basis?.ToLowerInvariant() ?? "coverage-term", status.TermId,
            status.Cancellation?.ChangeId, status.Cancellation?.Version, []);
        return new(status.State, status.Basis, status.EvidenceState, status.TermId, status.TimeZone, status.StartsAt,
            status.PaidThrough, status.GraceEndsAt, status.AccessEndsAt, "Computed", revision, next, status.Commercial);
    }

    /// <summary>Future agreement boundaries named by the retained facts and the evaluated term, nearest first.</summary>
    public static DateTimeOffset[] Candidates(ShopCoverage? coverage, SubscriptionTermStatusV1? now, DateTimeOffset at)
    {
        var rows = new[] { coverage?.Term }.Concat(coverage?.Grants ?? []).Concat(coverage?.PaidPredecessors ?? [])
            .OfType<TermFactsRow>();
        var instants = rows.SelectMany(row => new DateTimeOffset?[] { row.StartsAt, row.EndsAt, row.PaidFrom, row.HandoffEndsAt,
                row.Trial?.ExtendedEndsAt, row.PlanSwitchAt, row.RefundBoundary?.PaidThrough, row.RefundBoundary?.AccessEndsAt })
            .Concat([coverage?.ConvertedPaidStartsAt, now?.PaidThrough, now?.GraceEndsAt, now?.AccessEndsAt, now?.NextDeadline])
            .OfType<DateTimeOffset>();
        return [.. instants.Where(instant => instant > at).Distinct().Order()];
    }

#pragma warning disable CA1062 // An explicit null guard on candidates and readAt would change exception behavior.
    /// <summary>
    /// The first candidate at which the agreement evaluates differently from now. Coverage can switch source at a
    /// candidate (a trial conversion's paid start, a courtesy-to-paid cutover), so any candidate the evaluation-time
    /// facts would change, or that is a conversion start, is confirmed against the facts read at that instant.
    /// </summary>
    public static async Task<(DateTimeOffset At, string[] Causes, SubscriptionTermStatusV1? Later)?> FirstChangeAsync(
        ShopCoverage? coverage, SubscriptionTermStatusV1? now, DateTimeOffset[] candidates,
        Func<DateTimeOffset, Task<ShopCoverage?>> readAt)
    {
        foreach (var instant in candidates)
        {
            var later = SubscriptionStatusProjection.Choose(coverage, instant, commercial: false);
            if (Key(later) == Key(now) && instant != coverage?.ConvertedPaidStartsAt)
            {
                continue;
            }

            later = SubscriptionStatusProjection.Choose(await readAt(instant), instant, commercial: false);
            if (Key(later) != Key(now))
            {
                return (instant, [Cause(now, later)], later);
            }
        }
        return null;
    }
#pragma warning restore CA1062

    private static (string?, string?, Guid?) Key(SubscriptionTermStatusV1? status) => (status?.State, status?.Basis, status?.TermId);

    private static string Cause(SubscriptionTermStatusV1? now, SubscriptionTermStatusV1? later) => (now, later) switch
    {
        ({ State: "Scheduled" }, _) => "TermStarts",
        (null, _) => "TermStarts",
        ({ Basis: var before }, { Basis: { } after }) when before != after => after + "CoverageStarts",
        ({ State: "Active", Basis: "Paid" }, { State: "Grace" }) => "PaidThroughEnds",
        ({ State: "Grace" }, _) => "GraceEnds",
        ({ State: "Active", Basis: "Trial" }, _) => "TrialEnds",
        ({ State: "Active", Basis: "Complimentary" }, _) => "GrantEnds",
        (_, { TermId: var next }) when next != now.TermId => "TermChanges",
        _ => "AgreementChanges",
    };
}
