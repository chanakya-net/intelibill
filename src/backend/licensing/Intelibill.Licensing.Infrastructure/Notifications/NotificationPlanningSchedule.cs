using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Notifications;

internal sealed class NotificationPlanningSchedule(LicensingDbContext db) : INotificationPlanningSchedule
{
    private const int RequestPageSize = 100;

    public async Task<int> RequestLiveAccountsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var total = 0;
        Guid? after = null;
        while (true)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await EnterPlannerAsync(ct);
            // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
            var accounts = await db.Database.SqlQuery<Guid>($"""
                INSERT INTO public.notification_planning_schedule AS s (account_id, change_pending)
                SELECT d.account_id, true FROM public.due_notification_planning({now}, {after}, {RequestPageSize}) d
                ON CONFLICT (account_id) DO UPDATE SET change_pending = true, revision = s.revision + 1
                RETURNING s.account_id AS "Value"
                """).ToListAsync(ct);
            await tx.CommitAsync(ct);
            total += accounts.Count;
            if (accounts.Count < RequestPageSize)
            {
                return total;
            }

            after = accounts.Max();
        }
    }

    public async Task<IReadOnlyList<DueNotificationPlanning>> ReadDueAsync(DateTimeOffset now, int take, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnterPlannerAsync(ct);
        var rows = await db.Set<NotificationPlanningScheduleRecord>()
            .AsNoTracking()
            .Where(persistedRow => (persistedRow.ChangePending
                || persistedRow.PlanAt <= now))
            .OrderBy(persistedRow => persistedRow.AccountId)
            .Take(take)
            .Select(
                persistedRow => new DueRow(persistedRow.AccountId, (long)persistedRow.Revision))
            .ToListAsync(ct);
        await tx.CommitAsync(ct);
        return [..rows
            .Select(row => new DueNotificationPlanning(row.AccountId, row.Revision))];
    }

    public async Task CompleteAsync(
        DueNotificationPlanning planned,
        DateTimeOffset? nextPlanAt,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnterPlannerAsync(ct);
        if (nextPlanAt is { } planAt)
        {
            await db.Set<NotificationPlanningScheduleRecord>()
                .Where(
                    persistedRow => (persistedRow.AccountId == planned.AccountId
                    && persistedRow.Revision == planned.Revision))
                .ExecuteUpdateAsync(
                    setters => setters
                .SetProperty(persistedRow => persistedRow.ChangePending, false)
                .SetProperty(persistedRow => persistedRow.PlanAt, planAt),
                    ct);
        }
        else
        {
            await db.Set<Intelibill.Licensing.Infrastructure.Data.Records.NotificationPlanningScheduleRecord>()
                .Where(row => row.AccountId == planned.AccountId
                    && row.Revision == planned.Revision)
                .ExecuteDeleteAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    private Task<int> EnterPlannerAsync(
        CancellationToken ct) => db.SetLocalConfigAsync(LicensingSessionSetting.NotificationPlanner, "on", ct);

    private sealed record DueRow(Guid AccountId, long Revision);
}
