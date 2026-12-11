using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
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
/// this store locks the row under its account's scope, writes the change only while the row still matches what the
/// policy read, and records its history event in the same transaction.
/// </summary>
internal sealed partial class NotificationEmailDeliveryStore(
    LicensingDbContext db,
    [FromKeyedServices(SubscriptionStatusRegistration.ClockKey)] TimeProvider businessClock,
    [FromKeyedServices(BillingNotificationWorker.LeaseClock)] TimeProvider leaseClock)
{
    private const int CandidateBatch = 16;

    private sealed record Candidate(Guid Id, Guid AccountId);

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
        var due = businessClock.GetUtcNow();
        await EnterAsync(null, ct);
        var candidates = await ReadCandidatesAsync(due, now, ct);
        foreach (var candidate in candidates)
        {
            // Each candidate is locked and rechecked under its own account's policies; another worker may hold it.
            await EnterAsync(candidate.AccountId, ct);
            if (await LockIfDueAsync(candidate, due, now, ct) is not [var row])
            {
                continue;
            }

            var change = NotificationEmailDeliveryPolicy.Claim(row.Current, now, Guid.NewGuid());
            if (!await WriteClaimAsync(row, change.Next, ct))
            {
                return new(false, null);
            }

            await RecordAsync(row, change.Event, ct);
            await tx.CommitAsync(ct);
            return new(true, change.Next.LeaseToken is { } token ? new(row.Id, row.AccountId, token) : null);
        }
        return new(false, null);
    }

    internal Task<int> EnterAsync(
        Guid? account,
        CancellationToken ct) =>
        db.SetLocalConfigsAsync(
            [
            (LicensingSessionSetting.NotificationPlanner, "on"),
            (LicensingSessionSetting.NoticeEmailWorker, "on"),
            (LicensingSessionSetting.BillingAccountId, account?.ToString("D") ?? "")],
            ct);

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
        {
            return false;
        }

        if (NotificationEmailDeliveryPolicy.Advance(row.Current, lease.Token, from, to, now, reason) is not { } change)
        {
            return false;
        }

        if (!await WriteAdvanceAsync(lease, from, change.Next, now, ct))
        {
            return false;
        }

        await RecordAsync(row, change.Event, ct);
        return true;
    }

    /// <summary>
    /// Keys of the next due deliveries across accounts: expired leases, due retries and due pending deliveries,
    /// earliest first. The read-only entry point answers only the email worker scope and returns no other column.
    /// </summary>
    private Task<List<Candidate>> ReadCandidatesAsync(
        DateTimeOffset due,
        DateTimeOffset now,
        CancellationToken ct) =>
        db.DueNoticeEmailCandidates(due, now, CandidateBatch)
        .AsNoTracking()
        .Select(
            persistedRow => new Candidate((Guid)persistedRow.Id!, (Guid)persistedRow.AccountId!))
        .ToListAsync(ct);

    private Task<List<DeliveryRow>> LockIfDueAsync(
        Candidate candidate,
        DateTimeOffset due,
        DateTimeOffset now,
        CancellationToken ct) =>
        (
        from d in db.Set<Intelibill.Licensing.Domain.Entities.NotificationEmailDelivery>()
        .AsNoTracking()
        where (((d.Id == candidate.Id)
            && (d.AccountId == candidate.AccountId))
            && ((((((d.State == "Sending"
            || d.State == "Leased")
            && (d.LeaseExpiresAt <= now)))
            || ((((d.State == "RetryPending")
            && (d.NextAttemptAt <= now))
            && (d.DueAt <= due))))
            || (((d.State == "Pending")
            && (d.DueAt <= due))))))
        select new DeliveryRow(
            d.Id,
            d.AccountId,
            (d.JobId != null),
            d.State,
            (int)d.Attempts,
            (Guid?)d.LeaseToken,
            (DateTimeOffset?)d.LeaseExpiresAt,
            (DateTimeOffset?)d.NextAttemptAt,
            (DateTimeOffset?)d.LastAttemptAt,
            (DateTimeOffset?)d.OutcomeAt))
        .ForUpdateSkipLocked()
        .ToListAsync(ct);

    private Task<List<DeliveryRow>> LockAsync(EmailLease lease, CancellationToken ct) =>
        (
        from d in db.Set<Intelibill.Licensing.Domain.Entities.NotificationEmailDelivery>()
        .AsNoTracking()
        where ((d.Id == lease.Id)
            && (d.AccountId == lease.AccountId))
        select new DeliveryRow(
            d.Id,
            d.AccountId,
            (d.JobId != null),
            d.State,
            (int)d.Attempts,
            (Guid?)d.LeaseToken,
            (DateTimeOffset?)d.LeaseExpiresAt,
            (DateTimeOffset?)d.NextAttemptAt,
            (DateTimeOffset?)d.LastAttemptAt,
            (DateTimeOffset?)d.OutcomeAt))
        .ForUpdate()
        .ToListAsync(ct);

    private async Task<bool> WriteClaimAsync(
        DeliveryRow due,
        NotificationEmailDeliveryState next,
        CancellationToken ct) =>
        await db.Set<NotificationEmailDelivery>()
        .Where(
            persistedRow => (((persistedRow.Id == due.Id
            && persistedRow.AccountId == due.AccountId)
            && persistedRow.State == due.State)
            && persistedRow.Attempts == due.Attempts))
        .ExecuteUpdateAsync(
            setters => setters
        .SetProperty(persistedRow => persistedRow.State, next.State)
        .SetProperty(persistedRow => persistedRow.Attempts, next.Attempts)
        .SetProperty(persistedRow => persistedRow.LeaseToken, next.LeaseToken)
        .SetProperty(persistedRow => persistedRow.LeaseExpiresAt, next.LeaseExpiresAt)
        .SetProperty(persistedRow => persistedRow.NextAttemptAt, next.NextAttemptAt)
        .SetProperty(persistedRow => persistedRow.LastAttemptAt, next.LastAttemptAt)
        .SetProperty(persistedRow => persistedRow.OutcomeAt, next.OutcomeAt),
            ct) == 1;

    private async Task<bool> WriteAdvanceAsync(
        EmailLease lease,
        string from,
        NotificationEmailDeliveryState next,
        DateTimeOffset now,
        CancellationToken ct) =>
        await db.Set<NotificationEmailDelivery>()
        .Where(
            persistedRow => ((((persistedRow.Id == lease.Id
            && persistedRow.AccountId == lease.AccountId)
            && (persistedRow.LeaseToken != null
            && persistedRow.LeaseToken == lease.Token))
            && persistedRow.State == from)
            && persistedRow.LeaseExpiresAt > now))
        .ExecuteUpdateAsync(
            setters => setters
        .SetProperty(persistedRow => persistedRow.State, next.State)
        .SetProperty(persistedRow => persistedRow.LeaseToken, next.LeaseToken)
        .SetProperty(persistedRow => persistedRow.LeaseExpiresAt, next.LeaseExpiresAt)
        .SetProperty(persistedRow => persistedRow.NextAttemptAt, next.NextAttemptAt)
        .SetProperty(persistedRow => persistedRow.OutcomeAt, next.OutcomeAt),
            ct) == 1;

    private async Task<int> RecordAsync(DeliveryRow delivery, NotificationEmailEvent change, CancellationToken ct)
    {
        var statementRow = CreateNotificationEmailEventRecordForRecord(delivery, change);
        await using var statementWrite = await db.CreateStatementWriteAsync(ct);
        statementWrite.Add(statementRow);
        return await statementWrite.SaveChangesAsync(ct);
    }
}
