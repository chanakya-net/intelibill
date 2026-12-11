using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class ExportJobRepository(ApplicationDbContext db) : IExportJobRepository
{
    public Task<ExportJob?> GetByIdForShopAsync(
        Guid shopId,
        Guid jobId,
        CancellationToken cancellationToken = default) =>
        db.ExportJobs.AsNoTracking()
            .SingleOrDefaultAsync(
                job => job.ShopId == shopId && job.Id == jobId,
                cancellationToken);

    public Task<ExportJob?> GetByOperationKeyAsync(
        Guid shopId,
        string operationKey,
        CancellationToken cancellationToken = default) =>
        db.ExportJobs.AsNoTracking()
            .SingleOrDefaultAsync(
                job => job.ShopId == shopId && job.OperationKey == operationKey,
                cancellationToken);

    public Task<int> CountActiveForShopAsync(
        Guid shopId,
        CancellationToken cancellationToken = default) =>
        db.ExportJobs.AsNoTracking()
            .CountAsync(
                job => job.ShopId == shopId
                    && (job.State == ExportJobState.Queued || job.State == ExportJobState.Running),
                cancellationToken);

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<(IReadOnlyList<ExportJob> Items, bool HasMore)> ListForShopAsync(
        Guid shopId,
        ExportJobState? state,
        ExportJobKind? kind,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        int limit,
        CancellationToken cancellationToken = default)
#pragma warning restore IB1004
    {
        var query = db.ExportJobs.AsNoTracking()
            .Where(job => job.ShopId == shopId);

        if (state.HasValue)
        {
            query = query.Where(job => job.State == state.Value);
        }

        if (kind.HasValue)
        {
            query = query.Where(job => job.Kind == kind.Value);
        }

        if (cursorCreatedAt.HasValue && cursorId.HasValue)
        {
            var createdAt = cursorCreatedAt.Value;
            var id = cursorId.Value;
            query = query.Where(job =>
                job.CreatedAt < createdAt
                || (job.CreatedAt == createdAt && job.Id.CompareTo(id) < 0));
        }

        var page = await query
            .OrderByDescending(job => job.CreatedAt)
            .ThenByDescending(job => job.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = page.Count > limit;
        var items = hasMore ? page.Take(limit).ToList() : page;
        return (items, hasMore);
    }

    public async Task AddAsync(ExportJob job, CancellationToken cancellationToken = default) =>
        await db.ExportJobs.AddAsync(job, cancellationToken);
}
