using System.Data.Common;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Notifications;

public sealed record ScheduledPlanningSettings(int MaxAccounts, int TermPageSize, int MemberPageSize, TimeSpan PreDue);

public sealed record ScheduledPlanningPass(int Planned, int Deferred, int Inserted);

/// <summary>
/// Plans only the accounts whose schedule is due, so a quiet account causes no signed merchant lookup. Each planned
/// account is rescheduled for shortly before its next reminder, when the merchant-owned recipients are read again.
/// </summary>
public sealed class ScheduledNotificationPlanning(
    INotificationPlanningSchedule schedule,
    NotificationPlanner planner,
    TimeProvider statusClock)
{
    public Task<int> RequestLiveAccountsAsync(CancellationToken ct) =>
        schedule.RequestLiveAccountsAsync(SubscriptionStatusProjection.EvaluationInstant(statusClock), ct);

#pragma warning disable CA1062 // An explicit null guard on settings would change exception behavior.
    public async Task<ScheduledPlanningPass> PlanDueAsync(ScheduledPlanningSettings settings, CancellationToken ct)
    {
        var now = SubscriptionStatusProjection.EvaluationInstant(statusClock);
        var due = await schedule.ReadDueAsync(now, Math.Clamp(settings.MaxAccounts, 1, 1000), ct);
        var planned = 0;
        var inserted = 0;
        foreach (var item in due)
        {
            var result = await PlanOneAsync(item, now, settings, ct);
            if (result?.Commit is not { } commit)
            {
                continue;
            }

            await schedule.CompleteAsync(item, result.NextPlanAt, ct);
            planned++;
            inserted += commit.Inserted;
        }

        return new ScheduledPlanningPass(planned, due.Count - planned, inserted);
    }
#pragma warning restore CA1062

    private async Task<ScheduledPlanResult?> PlanOneAsync(
        DueNotificationPlanning item,
        DateTimeOffset now,
        ScheduledPlanningSettings settings,
        CancellationToken ct)
    {
        try
        {
            return await planner.PlanScheduledAccountAsync(
                item.AccountId,
                now,
                settings.PreDue,
                settings.TermPageSize,
                settings.MemberPageSize,
                ct);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && error is DbException or TimeoutException)
        {
            return null;
        }
    }
}
