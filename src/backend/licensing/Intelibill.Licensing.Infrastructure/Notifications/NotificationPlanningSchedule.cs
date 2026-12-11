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
            var accounts = await db.Database.SqlQuery<Guid>($"""
                INSERT INTO public.notification_planning_schedule AS s (account_id, change_pending)
                SELECT d.account_id, true FROM public.due_notification_planning({now}, {after}, {RequestPageSize}) d
                ON CONFLICT (account_id) DO UPDATE SET change_pending = true, revision = s.revision + 1
                RETURNING s.account_id AS "Value"
                """).ToListAsync(ct);
            await tx.CommitAsync(ct);
            total += accounts.Count;
            if (accounts.Count < RequestPageSize)
                return total;

            after = accounts.Max();
        }
    }

    public async Task<IReadOnlyList<DueNotificationPlanning>> ReadDueAsync(DateTimeOffset now, int take, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnterPlannerAsync(ct);
        var rows = await db.Database.SqlQuery<DueRow>($"""
            SELECT account_id, revision FROM public.notification_planning_schedule
            WHERE change_pending OR plan_at <= {now}
            ORDER BY account_id LIMIT {take}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return [.. rows.Select(row => new DueNotificationPlanning(row.AccountId, row.Revision))];
    }

    public async Task CompleteAsync(DueNotificationPlanning planned, DateTimeOffset? nextPlanAt, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnterPlannerAsync(ct);
        if (nextPlanAt is { } planAt)
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE public.notification_planning_schedule SET change_pending = false, plan_at = {planAt}
                WHERE account_id = {planned.AccountId} AND revision = {planned.Revision}
                """, ct);
        }
        else
        {
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM public.notification_planning_schedule
                WHERE account_id = {planned.AccountId} AND revision = {planned.Revision}
                """, ct);
        }

        await tx.CommitAsync(ct);
    }

    private Task<int> EnterPlannerAsync(CancellationToken ct) =>
        db.SetLocalConfigAsync("app.notification_planner", "on", ct);

    private sealed record DueRow(Guid AccountId, long Revision);
}
