using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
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
            catch (Exception exception)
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
    TallyExportTracking tracking)
{
    private const int ShopPageSize = 100;

    public async Task PurgeExpiredAsync(DateTimeOffset now, CancellationToken ct)
    {
        Guid? cursor = null;
        while (true)
        {
            var shops = await ReadShopPageAsync(cursor, ct);
            foreach (var shopId in shops)
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                // The internal retention sweep visits registered shops one at a time without bypassing tenant policies.
                await tenantScope.EnterAsync(shopId, ct);
                await tracking.ExpireContentAsync(shopId, now, ct);
                await transaction.CommitAsync(ct);
            }

            if (shops.Count < ShopPageSize)
            {
                return;
            }

            cursor = shops[^1];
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
