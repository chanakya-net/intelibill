namespace Intelibill.Licensing.Application.Notifications;

public sealed record DueNotificationPlanning(Guid AccountId, long Revision);

/// <summary>
/// Durable record of when an account next needs reminder planning: at once after a committed billing change, or
/// shortly before one of its reminders falls due. An account with neither has no row and costs no merchant lookup.
/// </summary>
public interface INotificationPlanningSchedule
{
    /// <summary>Marks every account with a live term as due. Covers accounts planned before the schedule existed.</summary>
    Task<int> RequestLiveAccountsAsync(DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<DueNotificationPlanning>> ReadDueAsync(DateTimeOffset now, int take, CancellationToken ct);

    /// <summary>
    /// Records the next planning instant, or clears the row when none remains. A change committed since the row was
    /// read has advanced its revision, so the account stays due.
    /// </summary>
    Task CompleteAsync(DueNotificationPlanning planned, DateTimeOffset? nextPlanAt, CancellationToken ct);
}
