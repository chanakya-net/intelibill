using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Storage;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Exports;

[LicenceAction(LicenceAction.InternalService)]
internal sealed partial class ExportJobRetentionWorker(
    IServiceScopeFactory scopes,
    IOptions<ExportJobOptions> options,
    TimeProvider clock,
    ILogger<ExportJobRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.RetentionSweepMinutes));
        using var timer = new PeriodicTimer(interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var retention = scope.ServiceProvider.GetRequiredService<ExportJobRetentionService>();
                await retention.PurgeExpiredAsync(clock.GetUtcNow(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogRetentionFailure(logger, ex.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Export job retention sweep failed ({Cause}).")]
    private static partial void LogRetentionFailure(ILogger logger, string cause);
}

public sealed class ExportJobRetentionService(
    ApplicationDbContext db,
    ITenantWriteScope tenantScope,
    ITenantFileStore fileStore)
{
    // Matches the LIMIT of public.expired_export_job_shops: a short page means the last page.
    private const int ShopPageSize = 100;
    private const int ExpiredBatchSize = 100;

    public async Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var totalExpired = 0;
        var cursor = Guid.Empty;

        while (true)
        {
            var shops = await ReadExpiredShopPageAsync(now, cursor, cancellationToken);
            foreach (var shopId in shops)
            {
                totalExpired += await PurgeShopExpiredAsync(shopId, now, cancellationToken);
            }

            if (shops.Count < ShopPageSize)
            {
                return totalExpired;
            }

            cursor = shops[^1];
        }
    }

    private async Task<int> PurgeShopExpiredAsync(
        Guid shopId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var purged = 0;
        while (true)
        {
            var batch = await ReadExpiredBatchAsync(shopId, now, cancellationToken);
            if (batch.Count == 0)
            {
                return purged;
            }

            // Delete blobs outside any database transaction so network I/O never holds DB connections/locks.
            foreach (var item in batch)
            {
                if (!string.IsNullOrWhiteSpace(item.StorageKey))
                {
                    await fileStore.DeleteAsync(shopId, item.StorageKey, cancellationToken);
                }
            }

            var ids = batch.Select(item => item.Id).ToArray();
            await MarkJobsExpiredAsync(shopId, ids, now, cancellationToken);
            purged += batch.Count;

            if (batch.Count < ExpiredBatchSize)
            {
                return purged;
            }
        }
    }

    private async Task<List<ExpiredJobRef>> ReadExpiredBatchAsync(
        Guid shopId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(shopId, cancellationToken);

        var items = await db.ExportJobs.AsNoTracking()
            .Where(job =>
                job.ShopId == shopId
                && job.State == ExportJobState.Completed
                && job.ExpiresAt != null
                && job.ExpiresAt <= now)
            .OrderBy(job => job.ExpiresAt)
            .ThenBy(job => job.Id)
            .Take(ExpiredBatchSize)
            .Select(job => new ExpiredJobRef(job.Id, job.StorageKey))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return items;
    }

    private async Task MarkJobsExpiredAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(shopId, cancellationToken);

        await db.ExportJobs
            .Where(job =>
                job.ShopId == shopId
                && job.State == ExportJobState.Completed
                && ids.Contains(job.Id))
            .ExecuteUpdateAsync(
                updates => updates
                    .SetProperty(job => job.State, ExportJobState.Expired)
                    .SetProperty(job => job.StorageKey, (string?)null)
                    .SetProperty(job => job.UpdatedAt, now),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    // Only shops holding expired completed exports; the lookup refuses callers with a shop or user context.
    private Task<List<Guid>> ReadExpiredShopPageAsync(
        DateTimeOffset now,
        Guid after,
        CancellationToken cancellationToken) =>
        db.ExpiredExportJobShops(now, after)
        .AsNoTracking()
        .Select(persistedRow => (Guid)persistedRow.ShopId!)
        .ToListAsync(cancellationToken);

    private sealed record ExpiredJobRef(Guid Id, string? StorageKey);
}
