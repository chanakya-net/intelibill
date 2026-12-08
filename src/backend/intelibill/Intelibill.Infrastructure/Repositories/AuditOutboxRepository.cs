using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed record PendingAuditShop(Guid ShopId, DateTimeOffset OldestOccurredAt);

/// <summary>
/// Persistence operations for <c>public.audit_outbox</c>. This is the only class allowed
/// to delete shipped rows from <c>audit_outbox</c>.
/// </summary>
internal sealed class AuditOutboxRepository(ApplicationDbContext db)
{
    public const int ShopPageSize = 100;

    public Task<List<PendingAuditShop>> ReadPendingShopPageAsync(
        Guid afterShopId,
        CancellationToken cancellationToken) =>
        db.Database
            .SqlQuery<PendingAuditShop>(
                $"""
                SELECT shop_id AS "ShopId", oldest_occurred_at AS "OldestOccurredAt"
                FROM public.audit_outbox_pending_shops({afterShopId})
                """)
            .ToListAsync(cancellationToken);

    public Task<List<AuditOutboxItem>> ReadBatchAsync(
        Guid shopId,
        int maxBatchEvents,
        CancellationToken cancellationToken) =>
        db.AuditOutboxEntries
            .AsNoTracking()
            .Where(entry => entry.ShopId == shopId)
            .OrderBy(entry => entry.Id)
            .Take(maxBatchEvents)
            .Select(entry => new AuditOutboxItem(
                entry.Id,
                entry.EventId,
                entry.ShopId,
                entry.OccurredAt,
                entry.Payload))
            .ToListAsync(cancellationToken);

    public Task<int> DeleteShippedAsync(
        Guid shopId,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return Task.FromResult(0);
        }

        var idArray = ids as long[] ?? [.. ids];
        return db.AuditOutboxEntries
            .Where(entry => entry.ShopId == shopId && idArray.Contains(entry.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
