using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed record PendingIdentityAuditUser(Guid UserId, DateTimeOffset OldestOccurredAt);

/// <summary>
/// Persistence operations for <c>public.identity_audit_outbox</c>. This is the only class allowed
/// to delete shipped rows from <c>identity_audit_outbox</c>.
/// </summary>
internal sealed class IdentityAuditOutboxRepository(ApplicationDbContext db)
{
    public const int UserPageSize = 100;

    public Task<List<PendingIdentityAuditUser>> ReadPendingUserPageAsync(
        Guid afterUserId,
        CancellationToken cancellationToken) =>
        db.Database
            .SqlQuery<PendingIdentityAuditUser>(
                $"""
                SELECT user_id, min(occurred_at) AS oldest_occurred_at
                FROM public.identity_audit_outbox
                WHERE user_id > {afterUserId}
                GROUP BY user_id
                ORDER BY user_id
                LIMIT {UserPageSize}
                """)
            .ToListAsync(cancellationToken);

    public Task<List<IdentityAuditOutboxItem>> ReadBatchAsync(
        Guid userId,
        int maxBatchEvents,
        CancellationToken cancellationToken) =>
        db.IdentityAuditOutboxEntries
            .AsNoTracking()
            .Where(entry => entry.UserId == userId)
            .OrderBy(entry => entry.Id)
            .Take(maxBatchEvents)
            .Select(entry => new IdentityAuditOutboxItem(
                entry.Id,
                entry.EventId,
                entry.UserId,
                entry.OccurredAt,
                entry.Payload))
            .ToListAsync(cancellationToken);

    public Task<int> DeleteShippedAsync(
        Guid userId,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return Task.FromResult(0);
        }

        var idArray = ids as long[] ?? [.. ids];
        return db.IdentityAuditOutboxEntries
            .Where(entry => entry.UserId == userId && idArray.Contains(entry.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
