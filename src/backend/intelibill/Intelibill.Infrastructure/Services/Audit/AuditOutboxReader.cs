using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Read-only outbox reader for the owner audit query's first phase.
/// Runs under forced RLS via <see cref="ApplicationDbContext"/> and never mutates rows.
/// </summary>
internal sealed class AuditOutboxReader(ApplicationDbContext db) : IAuditOutboxReader
{
    public async Task<IReadOnlyList<AuditOutboxItem>> ReadPendingDescendingAsync(
        Guid shopId,
        long? beforeId,
        int maxRows,
        CancellationToken cancellationToken = default)
    {
        if (maxRows <= 0)
        {
            return [];
        }

        var query = db.AuditOutboxEntries
            .AsNoTracking()
            .Where(entry => entry.ShopId == shopId);

        if (beforeId.HasValue)
        {
            var upperId = beforeId.Value;
            query = query.Where(entry => entry.Id < upperId);
        }

        return await query
            .OrderByDescending(entry => entry.Id)
            .Take(maxRows)
            .Select(entry => new AuditOutboxItem(
                entry.Id,
                entry.EventId,
                entry.ShopId,
                entry.OccurredAt,
                entry.Payload))
            .ToListAsync(cancellationToken);
    }
}
