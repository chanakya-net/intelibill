using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Drains pending rows from <c>public.identity_audit_outbox</c> per user into WORM Blob storage
/// under <c>accounts/{userId:N}/{yyyy}/{MM}/{dd}.ndjson.gz</c> in the shared <c>audit</c>
/// container. Uses two short DB transactions per batch (read, then delete) with Blob calls
/// outside any transaction. Only a Blob failure retains rows.
/// </summary>
internal sealed partial class IdentityAuditShipper(
    IIdentityAuditOutboxStore outboxStore,
    IIdentityAuditArchive archive,
    IOptions<AuditOptions> options,
    AuditMetrics metrics,
    ILogger<IdentityAuditShipper> logger)
{
    public async Task<int> ShipPendingAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        _ = now;
        var totalShipped = 0;
        var cursor = Guid.Empty;

        while (true)
        {
            var page = await ReadUserPageAsync(cursor, cancellationToken);

            foreach (var user in page)
            {
                totalShipped += await ShipUserAsync(user.UserId, cancellationToken);
            }

            if (page.Count < IdentityAuditOutboxRepository.UserPageSize)
            {
                break;
            }

            cursor = page[^1].UserId;
        }

        return totalShipped;
    }

    internal async Task<int> ShipUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var shipped = 0;

        for (var batchNumber = 0; batchNumber < settings.MaxBatchesPerShopPerRun; batchNumber++)
        {
            var rows = await ReadBatchAsync(userId, settings.MaxBatchEvents, cancellationToken);
            if (rows.Count == 0)
            {
                break;
            }

            if (!await ShipBatchToBlobAsync(userId, rows, cancellationToken))
            {
                break;
            }

            if (!await DeleteShippedBatchAsync(userId, rows, cancellationToken))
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

    private async Task<bool> ShipBatchToBlobAsync(
        Guid userId,
        IReadOnlyList<IdentityAuditOutboxItem> rows,
        CancellationToken cancellationToken)
    {
        var dayGroups = GroupByUtcDay(rows);

        foreach (var (utcDay, dayItems) in dayGroups)
        {
            if (!await TryAppendBlobAsync(userId, utcDay, dayItems, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<bool> TryAppendBlobAsync(
        Guid userId,
        DateOnly utcDay,
        IReadOnlyList<IdentityAuditOutboxItem> dayItems,
        CancellationToken cancellationToken)
    {
        try
        {
            await archive.AppendAccountAsync(userId, utcDay, dayItems, cancellationToken);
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
            LogBlobAppendFailed(logger, userId, utcDay, ex.GetType().Name);
            return false;
        }
    }

    private async Task<IReadOnlyList<PendingIdentityAuditUser>> ReadUserPageAsync(
        Guid cursor,
        CancellationToken cancellationToken)
    {
        try
        {
            return await outboxStore.ReadPendingUserPageAsync(cursor, cancellationToken);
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

    private async Task<IReadOnlyList<IdentityAuditOutboxItem>> ReadBatchAsync(
        Guid userId,
        int maxBatchEvents,
        CancellationToken cancellationToken)
    {
        try
        {
            return await outboxStore.ReadBatchAsync(userId, maxBatchEvents, cancellationToken);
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
            LogDbStageFailed(logger, "read", userId, ex.GetType().Name);
            return [];
        }
    }

    private async Task<bool> DeleteShippedBatchAsync(
        Guid userId,
        IReadOnlyList<IdentityAuditOutboxItem> rows,
        CancellationToken cancellationToken)
    {
        var ids = rows.Select(row => row.Id).ToArray();
        try
        {
            await outboxStore.DeleteShippedAsync(userId, ids, cancellationToken);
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
            LogDbStageFailed(logger, "delete", userId, ex.GetType().Name);
            return false;
        }
    }

    internal static IReadOnlyList<(DateOnly UtcDay, IReadOnlyList<IdentityAuditOutboxItem> Items)> GroupByUtcDay(
        IReadOnlyList<IdentityAuditOutboxItem> rows)
    {
        var byDay = new SortedDictionary<DateOnly, List<IdentityAuditOutboxItem>>();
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
            .Select(pair => (pair.Key, (IReadOnlyList<IdentityAuditOutboxItem>)pair.Value))
            .ToArray();
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Identity audit Blob append failed for user {UserId} day {UtcDay} ({Cause}); outbox rows retained.")]
    private static partial void LogBlobAppendFailed(ILogger logger, Guid userId, DateOnly utcDay, string cause);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Identity audit outbox database {Operation} failed for user {UserId} ({Cause}).")]
    private static partial void LogDbStageFailed(ILogger logger, string operation, Guid userId, string cause);
}
