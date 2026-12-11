using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Storage;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Intelibill.Infrastructure.Services.Exports;

[LicenceAction(LicenceAction.InternalService)]
internal sealed partial class TallyExportRetentionWorker(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<TallyExportRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var cleanup = scope.ServiceProvider.GetRequiredService<TallyExportFileRetention>();
                await cleanup.PurgeExpiredAsync(clock.GetUtcNow(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogCleanupFailure(logger, exception.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tally export file retention sweep failed ({Cause}).")]
    private static partial void LogCleanupFailure(ILogger logger, string cause);
}

public sealed class TallyExportFileRetention(
    ApplicationDbContext db,
    ITenantWriteScope tenantScope,
    TallyExportTracking tracking,
    ITenantFileStore fileStore)
{
    private const int ShopPageSize = 100;
    private const int ExpiredBatchSize = 100;

    public async Task PurgeExpiredAsync(DateTimeOffset now, CancellationToken ct)
    {
        Guid? cursor = null;
        while (true)
        {
            var shops = await ReadShopPageAsync(cursor, ct);
            foreach (var shopId in shops)
            {
                await PurgeShopAsync(shopId, now, ct);
            }

            if (shops.Count < ShopPageSize)
            {
                return;
            }

            cursor = shops[^1];
        }
    }

    private async Task PurgeShopAsync(Guid shopId, DateTimeOffset now, CancellationToken ct)
    {
        while (true)
        {
            List<ExpiredTallyBatchFile> expired;
            await using (var readTransaction = await db.Database.BeginTransactionAsync(ct))
            {
                // The internal retention sweep visits registered shops one at a time without bypassing tenant policies.
                await tenantScope.EnterAsync(shopId, ct);
                expired = await tracking.ReadExpiredFilesAsync(shopId, now, ExpiredBatchSize, ct);
                await readTransaction.CommitAsync(ct);
            }

            if (expired.Count == 0)
            {
                return;
            }

            // Delete archive blobs outside any DB transaction so network I/O never holds connections or locks.
            foreach (var item in expired)
            {
                if (!string.IsNullOrWhiteSpace(item.StorageKey))
                {
                    await fileStore.DeleteAsync(shopId, item.StorageKey, ct);
                }
            }

            var ids = expired.Select(item => item.Id).ToArray();
            await using (var clearTransaction = await db.Database.BeginTransactionAsync(ct))
            {
                await tenantScope.EnterAsync(shopId, ct);
                await tracking.ClearExpiredFilesAsync(shopId, ids, ct);
                await clearTransaction.CommitAsync(ct);
            }

            if (expired.Count < ExpiredBatchSize)
            {
                return;
            }
        }
    }

    private Task<List<Guid>> ReadShopPageAsync(Guid? cursor, CancellationToken ct)
    {
        var shops = db.Shops.AsNoTracking();
        if (cursor is { } last)
        {
            shops = shops.Where(shop => shop.Id.CompareTo(last) > 0);
        }

        return shops.OrderBy(shop => shop.Id).Take(ShopPageSize).Select(shop => shop.Id).ToListAsync(ct);
    }
}
