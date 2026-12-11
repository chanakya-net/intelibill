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
        db.IdentityAuditOutboxEntries.AsNoTracking()
            .Where(entry => entry.UserId.CompareTo(afterUserId) > 0)
            .GroupBy(entry => entry.UserId)
            .OrderBy(group => group.Key)
            .Take(UserPageSize)
            .Select(group => new PendingIdentityAuditUser(group.Key, group.Min(entry => entry.OccurredAt)))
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
