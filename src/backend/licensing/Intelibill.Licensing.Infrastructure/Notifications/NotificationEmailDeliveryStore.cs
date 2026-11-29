using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Status;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Notifications;

internal sealed record EmailLease(Guid Id, Guid AccountId, Guid Token);
internal sealed record EmailClaim(bool Found, EmailLease? Lease);

/// <summary>
/// Claims and advances notice email deliveries. <see cref="NotificationEmailDeliveryPolicy"/> decides every change;
/// this store locks the row, writes the change only while the row still matches what the policy read, and records
/// its history event in the same transaction.
/// </summary>
internal sealed class NotificationEmailDeliveryStore(
    LicensingDbContext db,
    [FromKeyedServices(SubscriptionStatusRegistration.ClockKey)] TimeProvider businessClock,
    [FromKeyedServices(BillingNotificationWorker.LeaseClock)] TimeProvider leaseClock)
{
    private sealed record DeliveryRow(
        Guid Id,
        Guid AccountId,
        bool Reminder,
        string State,
        int Attempts,
        Guid? LeaseToken,
        DateTimeOffset? LeaseExpiresAt,
        DateTimeOffset? NextAttemptAt,
        DateTimeOffset? LastAttemptAt,
        DateTimeOffset? OutcomeAt)
    {
        internal NotificationEmailDeliveryState Current =>
            new(Reminder, State, Attempts, LeaseToken, LeaseExpiresAt, NextAttemptAt, LastAttemptAt, OutcomeAt);
    }

    internal async Task<EmailClaim> ClaimAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = leaseClock.GetUtcNow();
        await EnterAsync(null, ct);
        if (await LockNextDueAsync(businessClock.GetUtcNow(), now, ct) is not [var due])
            return new(false, null);

        var change = NotificationEmailDeliveryPolicy.Claim(due.Current, now, Guid.NewGuid());
        // The claim discovers across accounts; the write is scoped to the claimed delivery's account.
        await EnterAsync(due.AccountId, ct);
        if (!await WriteClaimAsync(due, change.Next, ct))
            return new(false, null);
        await RecordAsync(due, change.Event, ct);
        await tx.CommitAsync(ct);
        return new(true, change.Next.LeaseToken is { } token ? new(due.Id, due.AccountId, token) : null);
    }

    internal Task<int> EnterAsync(Guid? account, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT set_config('app.notification_planner','on',true), set_config('app.notice_email_worker','on',true),
                set_config('app.billing_account_id',{account?.ToString("D") ?? ""},true)
            """, ct);

    internal Task<bool> SuppressAsync(EmailLease lease, string reason, CancellationToken ct) =>
        AdvanceAsync(lease, NotificationEmailStates.Leased, NotificationEmailStates.Suppressed, leaseClock.GetUtcNow(), reason, ct);

    internal Task<bool> BeginSendAsync(EmailLease lease, CancellationToken ct) =>
        AdvanceAsync(lease, NotificationEmailStates.Leased, NotificationEmailStates.Sending, leaseClock.GetUtcNow(), null, ct);

    internal async Task FinishAsync(EmailLease lease, string expected, string outcome, CancellationToken ct, string? reason = null)
    {
        var now = leaseClock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnterAsync(lease.AccountId, ct);
        await AdvanceAsync(lease, expected, outcome, now, reason, ct);
        await tx.CommitAsync(ct);
    }

    private async Task<bool> AdvanceAsync(
        EmailLease lease,
        string from,
        string to,
        DateTimeOffset now,
        string? reason,
        CancellationToken ct)
    {
        if (await LockAsync(lease, ct) is not [var row])
            return false;
        if (NotificationEmailDeliveryPolicy.Advance(row.Current, lease.Token, from, to, now, reason) is not { } change)
            return false;
        if (!await WriteAdvanceAsync(lease, from, change.Next, now, ct))
            return false;
        await RecordAsync(row, change.Event, ct);
        return true;
    }

    /// <summary>
    /// Locks the next due delivery, skipping rows another worker holds: an expired lease first, then a due retry, then
    /// a due pending delivery, earliest first. The columns come from the locked row versions.
    /// </summary>
    private Task<List<DeliveryRow>> LockNextDueAsync(DateTimeOffset due, DateTimeOffset now, CancellationToken ct) =>
        db.Database.SqlQuery<DeliveryRow>($"""
            WITH expired AS MATERIALIZED (
                SELECT d.*, d.lease_expires_at AS ready_at FROM public.notification_email_deliveries d
                WHERE d.state IN ('Sending','Leased') AND d.lease_expires_at <= {now}
                ORDER BY d.lease_expires_at, d.id LIMIT 1 FOR UPDATE SKIP LOCKED
            ), retry AS MATERIALIZED (
                SELECT d.*, d.next_attempt_at AS ready_at FROM public.notification_email_deliveries d
                WHERE d.state = 'RetryPending' AND d.next_attempt_at <= {now} AND d.due_at <= {due}
                ORDER BY d.next_attempt_at, d.id LIMIT 1 FOR UPDATE SKIP LOCKED
            ), pending AS MATERIALIZED (
                SELECT d.*, d.due_at AS ready_at FROM public.notification_email_deliveries d
                WHERE d.state = 'Pending' AND d.due_at <= {due}
                ORDER BY d.due_at, d.id LIMIT 1 FOR UPDATE SKIP LOCKED
            )
            SELECT c.id, c.account_id, c.job_id IS NOT NULL AS reminder, c.state, c.attempts, c.lease_token,
                c.lease_expires_at, c.next_attempt_at, c.last_attempt_at, c.outcome_at
            FROM (SELECT * FROM expired UNION ALL SELECT * FROM retry UNION ALL SELECT * FROM pending) c
            ORDER BY c.ready_at, c.id
            LIMIT 1
            """).ToListAsync(ct);

    private Task<List<DeliveryRow>> LockAsync(EmailLease lease, CancellationToken ct) =>
        db.Database.SqlQuery<DeliveryRow>($"""
            SELECT d.id, d.account_id, d.job_id IS NOT NULL AS reminder, d.state, d.attempts, d.lease_token,
                d.lease_expires_at, d.next_attempt_at, d.last_attempt_at, d.outcome_at
            FROM public.notification_email_deliveries d
            WHERE d.id = {lease.Id} AND d.account_id = {lease.AccountId}
            FOR UPDATE
            """).ToListAsync(ct);

    private async Task<bool> WriteClaimAsync(DeliveryRow due, NotificationEmailDeliveryState next, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.notification_email_deliveries
            SET state = {next.State}, attempts = {next.Attempts}, lease_token = {next.LeaseToken},
                lease_expires_at = {next.LeaseExpiresAt}, next_attempt_at = {next.NextAttemptAt},
                last_attempt_at = {next.LastAttemptAt}, outcome_at = {next.OutcomeAt}
            WHERE id = {due.Id} AND account_id = {due.AccountId} AND state = {due.State} AND attempts = {due.Attempts}
            """, ct) == 1;

    private async Task<bool> WriteAdvanceAsync(
        EmailLease lease,
        string from,
        NotificationEmailDeliveryState next,
        DateTimeOffset now,
        CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.notification_email_deliveries
            SET state = {next.State}, lease_token = {next.LeaseToken}, lease_expires_at = {next.LeaseExpiresAt},
                next_attempt_at = {next.NextAttemptAt}, outcome_at = {next.OutcomeAt}
            WHERE id = {lease.Id} AND account_id = {lease.AccountId} AND lease_token = {lease.Token}
                AND state = {from} AND lease_expires_at > {now}
            """, ct) == 1;

    private Task<int> RecordAsync(DeliveryRow delivery, NotificationEmailEvent change, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.notification_email_events (id, delivery_id, account_id, attempt, state, reason, recorded_at)
            VALUES ({Guid.NewGuid()}, {delivery.Id}, {delivery.AccountId}, {change.Attempt}, {change.State}, {change.Reason},
                {change.RecordedAt})
            """, ct);
}
