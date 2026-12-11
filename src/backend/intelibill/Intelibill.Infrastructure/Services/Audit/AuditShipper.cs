using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Drains pending rows from <c>audit_outbox</c> per shop into WORM Blob storage and the 7-day Table
/// search copy. Uses two short DB transactions per batch (read, then delete) with network calls
/// outside any transaction. Only a Blob failure retains rows; Table failures are counted and skipped.
/// </summary>
internal sealed partial class AuditShipper(
    IAuditOutboxStore outboxStore,
    IAuditArchive archive,
    IAuditSearchIndex searchIndex,
    IOptions<AuditOptions> options,
    AuditMetrics metrics,
    ILogger<AuditShipper> logger)
{
    public async Task<int> ShipPendingAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var utcNow = now.ToUniversalTime();
        await EnsureRecentTablesBestEffortAsync(DateOnly.FromDateTime(utcNow.UtcDateTime), cancellationToken);

        var totalShipped = 0;
        var cursor = Guid.Empty;
        DateTimeOffset? oldestPending = null;

        while (true)
        {
            var page = await ReadShopPageAsync(cursor, cancellationToken);
            oldestPending = UpdateOldest(oldestPending, page);

            foreach (var shop in page)
            {
                totalShipped += await ShipShopAsync(shop.ShopId, utcNow, cancellationToken);
            }

            if (page.Count < AuditOutboxRepository.ShopPageSize)
            {
                break;
            }

            cursor = page[^1].ShopId;
        }

        PublishLag(utcNow, oldestPending);
        return totalShipped;
    }

    internal async Task<int> ShipShopAsync(
        Guid shopId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var todayUtc = DateOnly.FromDateTime(utcNow.UtcDateTime);
        var oldestSearchableDay = todayUtc.AddDays(-settings.SearchWindowDays);
        var shipped = 0;

        for (var batchNumber = 0; batchNumber < settings.MaxBatchesPerShopPerRun; batchNumber++)
        {
            var rows = await ReadBatchAsync(shopId, settings.MaxBatchEvents, cancellationToken);
            if (rows.Count == 0)
            {
                break;
            }

            if (!await ShipBatchToStorageAsync(shopId, rows, oldestSearchableDay, cancellationToken))
            {
                break;
            }

            if (!await DeleteShippedBatchAsync(shopId, rows, cancellationToken))
            {
                break;
            }

            metrics.RecordShippedEvents(rows.Count);
            shipped += rows.Count;

            if (rows.Count < settings.MaxBatchEvents)
            {
                break;
            }
        }

        return shipped;
    }

    private async Task<bool> ShipBatchToStorageAsync(
        Guid shopId,
        IReadOnlyList<AuditOutboxItem> rows,
        DateOnly oldestSearchableDay,
        CancellationToken cancellationToken)
    {
        var dayGroups = GroupByUtcDay(rows);

        foreach (var (utcDay, dayItems) in dayGroups)
        {
            if (!await TryAppendBlobAsync(shopId, utcDay, dayItems, cancellationToken))
            {
                return false;
            }

            await IndexTableBestEffortAsync(shopId, utcDay, dayItems, oldestSearchableDay, cancellationToken);
        }

        return true;
    }

    private async Task<bool> TryAppendBlobAsync(
        Guid shopId,
        DateOnly utcDay,
        IReadOnlyList<AuditOutboxItem> dayItems,
        CancellationToken cancellationToken)
    {
        try
        {
            await archive.AppendAsync(shopId, utcDay, dayItems, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            metrics.RecordShipFailure("blob");
            LogBlobAppendFailed(logger, shopId, utcDay, ex.GetType().Name);
            return false;
        }
    }

    private async Task IndexTableBestEffortAsync(
        Guid shopId,
        DateOnly utcDay,
        IReadOnlyList<AuditOutboxItem> dayItems,
        DateOnly oldestSearchableDay,
        CancellationToken cancellationToken)
    {
        if (utcDay < oldestSearchableDay)
        {
            metrics.RecordTableSkipped(dayItems.Count);
            LogTableOutsideWindow(logger, shopId, utcDay, dayItems.Count);
            return;
        }

        try
        {
            await searchIndex.IndexBatchAsync(shopId, utcDay, dayItems, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            metrics.RecordShipFailure("table");
            metrics.RecordTableSkipped(dayItems.Count);
            LogTableIndexSkipped(logger, shopId, utcDay, dayItems.Count, ex.GetType().Name);
        }
    }

    private async Task EnsureRecentTablesBestEffortAsync(DateOnly utcToday, CancellationToken cancellationToken)
    {
        try
        {
            await searchIndex.EnsureRecentTablesAsync(utcToday, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogTableBootstrapFailed(logger, ex.GetType().Name);
        }
    }

    private async Task<IReadOnlyList<PendingAuditShop>> ReadShopPageAsync(
        Guid cursor,
        CancellationToken cancellationToken)
    {
        try
        {
            return await outboxStore.ReadPendingShopPageAsync(cursor, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            metrics.RecordShipFailure("db");
            throw;
        }
    }

    private async Task<IReadOnlyList<AuditOutboxItem>> ReadBatchAsync(
        Guid shopId,
        int maxBatchEvents,
        CancellationToken cancellationToken)
    {
        try
        {
            return await outboxStore.ReadBatchAsync(shopId, maxBatchEvents, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            metrics.RecordShipFailure("db");
            LogDbStageFailed(logger, "read", shopId, ex.GetType().Name);
            return [];
        }
    }

    private async Task<bool> DeleteShippedBatchAsync(
        Guid shopId,
        IReadOnlyList<AuditOutboxItem> rows,
        CancellationToken cancellationToken)
    {
        var ids = rows.Select(row => row.Id).ToArray();
        try
        {
            await outboxStore.DeleteShippedAsync(shopId, ids, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            metrics.RecordShipFailure("db");
            LogDbStageFailed(logger, "delete", shopId, ex.GetType().Name);
            return false;
        }
    }

    private void PublishLag(DateTimeOffset utcNow, DateTimeOffset? oldestPending)
    {
        var lagSeconds = oldestPending.HasValue
            ? Math.Max(0.0, (utcNow - oldestPending.Value.ToUniversalTime()).TotalSeconds)
            : 0.0;

        metrics.SetOutboxLagSeconds(lagSeconds);

        var settings = options.Value;
        var thresholdSeconds = settings.LagAlertMultiplier * settings.ShipIntervalMinutes * 60.0;
        if (oldestPending.HasValue && lagSeconds > thresholdSeconds)
        {
            LogOutboxLagExceeded(logger, lagSeconds, thresholdSeconds);
        }
    }

    private static DateTimeOffset? UpdateOldest(
        DateTimeOffset? currentOldest,
        IReadOnlyList<PendingAuditShop> page)
    {
        var oldest = currentOldest;
        foreach (var shop in page)
        {
            if (oldest is null || shop.OldestOccurredAt < oldest.Value)
            {
                oldest = shop.OldestOccurredAt;
            }
        }

        return oldest;
    }

    internal static IReadOnlyList<(DateOnly UtcDay, IReadOnlyList<AuditOutboxItem> Items)> GroupByUtcDay(
        IReadOnlyList<AuditOutboxItem> rows)
    {
        var byDay = new SortedDictionary<DateOnly, List<AuditOutboxItem>>();
        foreach (var row in rows)
        {
            var day = DateOnly.FromDateTime(row.OccurredAt.UtcDateTime);
            if (!byDay.TryGetValue(day, out var list))
            {
                list = [];
                byDay[day] = list;
            }

            list.Add(row);
        }

        return byDay
            .Select(pair => (pair.Key, (IReadOnlyList<AuditOutboxItem>)pair.Value))
            .ToArray();
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Audit Blob append failed for shop {ShopId} day {UtcDay} ({Cause}); outbox rows retained.")]
    private static partial void LogBlobAppendFailed(ILogger logger, Guid shopId, DateOnly utcDay, string cause);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Audit Table indexing skipped {EventCount} event(s) for shop {ShopId} day {UtcDay} ({Cause}); Blob archive holds them.")]
    private static partial void LogTableIndexSkipped(
        ILogger logger,
        Guid shopId,
        DateOnly utcDay,
        int eventCount,
        string cause);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Audit Table indexing skipped {EventCount} event(s) outside the search window for shop {ShopId} day {UtcDay}.")]
    private static partial void LogTableOutsideWindow(
        ILogger logger,
        Guid shopId,
        DateOnly utcDay,
        int eventCount);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Audit Table pre-creation failed ({Cause}); Blob shipping continues.")]
    private static partial void LogTableBootstrapFailed(ILogger logger, string cause);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Audit outbox database {Operation} failed for shop {ShopId} ({Cause}).")]
    private static partial void LogDbStageFailed(ILogger logger, string operation, Guid shopId, string cause);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Audit outbox lag {LagSeconds:F0}s exceeds alert threshold {ThresholdSeconds:F0}s.")]
    private static partial void LogOutboxLagExceeded(ILogger logger, double lagSeconds, double thresholdSeconds);
}
