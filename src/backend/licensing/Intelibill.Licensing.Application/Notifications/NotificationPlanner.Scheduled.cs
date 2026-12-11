namespace Intelibill.Licensing.Application.Notifications;

/// <summary>A null commit means the merchant or the store was unavailable and the account must be planned again.</summary>
public sealed record ScheduledPlanResult(NotificationPlanCommitResult? Commit, DateTimeOffset? NextPlanAt);

public sealed partial class NotificationPlanner
{
    /// <summary>
    /// Plans one account and names the next instant it needs planning: <paramref name="preDue"/> before its next
    /// reminder that is not already inside that window.
    /// </summary>
    public async Task<ScheduledPlanResult> PlanScheduledAccountAsync(
        Guid accountId,
        DateTimeOffset now,
        TimeSpan preDue,
        int termPageSize,
        int memberPageSize,
        CancellationToken ct)
    {
        var (commit, dueTimes) = await PlanAccountWithDueTimesAsync(accountId, now, termPageSize, memberPageSize, ct);
        DateTimeOffset? next = null;
        foreach (var dueAt in dueTimes)
        {
            var planAt = dueAt - preDue;
            if (planAt > now && (next is null || planAt < next))
            {
                next = planAt;
            }
        }

        return new ScheduledPlanResult(commit, next);
    }

    private static DateTimeOffset[] FutureDueTimes(List<EvaluatedTermPlan> evaluatedTerms) =>
    [
        .. evaluatedTerms
            .SelectMany(term => term.CommercialThresholds
                .Concat(term.ShopPlans.SelectMany(shop => shop.Thresholds)))
            .Select(threshold => threshold.DueAt)
            .Distinct(),
    ];
}
