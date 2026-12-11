using Intelibill.Application.Common.Audit;
using Microsoft.Extensions.Logging;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Rebuilds daily Azure Table search copies from the immutable append-blob archive.
/// Deduplicates events by <c>id</c> and relies on <see cref="IAuditSearchIndex.IndexBatchAsync"/>
/// for 100-entity / 3 MiB batching, retries, and 409 idempotent fallback.
/// </summary>
internal sealed partial class AuditTableRebuilder(
    IAuditBlobReader blobReader,
    IAuditSearchIndex searchIndex,
    ILogger<AuditTableRebuilder> logger) : IAuditTableRebuilder
{
    private const int RebuildBatchSize = 500;

    public async Task<AuditTableRebuildResult> RebuildAsync(
        Guid? shopId,
        DateOnly fromUtcDay,
        DateOnly toUtcDay,
        CancellationToken cancellationToken = default)
    {
        var distinctShops = new HashSet<Guid>();
        var daysProcessed = 0;
        var totalIndexed = 0;
        var totalDuplicates = 0;

        for (var day = fromUtcDay; day <= toUtcDay; day = day.AddDays(1))
        {
            daysProcessed++;
            var targetShops = shopId.HasValue
                ? [shopId.Value]
                : await blobReader.ListShopsForDayAsync(day, cancellationToken);

            foreach (var targetShop in targetShops)
            {
                distinctShops.Add(targetShop);
                var (indexed, duplicates) = await RebuildShopDayAsync(targetShop, day, cancellationToken);
                totalIndexed += indexed;
                totalDuplicates += duplicates;
            }
        }

        LogRebuildCompleted(
            logger,
            fromUtcDay,
            toUtcDay,
            distinctShops.Count,
            daysProcessed,
            totalIndexed,
            totalDuplicates);

        return new AuditTableRebuildResult(
            distinctShops.Count,
            daysProcessed,
            totalIndexed,
            totalDuplicates);
    }

    private async Task<(int Indexed, int Duplicates)> RebuildShopDayAsync(
        Guid shopId,
        DateOnly utcDay,
        CancellationToken cancellationToken)
    {
        var deduplicator = new AuditEventDeduplicator();
        var batch = new List<AuditOutboxItem>(RebuildBatchSize);
        var indexed = 0;
        var duplicates = 0;

        await foreach (var line in blobReader.ReadDayLinesAsync(shopId, utcDay, cancellationToken))
        {
            if (!AuditEventParser.TryParse(line, out var parsed) || parsed is null)
            {
                continue;
            }

            if (!deduplicator.TryMarkSeen(parsed.EventId))
            {
                duplicates++;
                continue;
            }

            batch.Add(new AuditOutboxItem(0, parsed.EventId, shopId, parsed.OccurredAt, line));
            if (batch.Count >= RebuildBatchSize)
            {
                await searchIndex.IndexBatchAsync(shopId, utcDay, batch, cancellationToken);
                indexed += batch.Count;
                batch.Clear();
            }
        }

        if (batch.Count > 0)
        {
            await searchIndex.IndexBatchAsync(shopId, utcDay, batch, cancellationToken);
            indexed += batch.Count;
        }

        return (indexed, duplicates);
    }

#pragma warning disable IB1004 // Keep structured log arguments aligned with the event template.
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Audit table rebuild for {FromDay}..{ToDay}: shops={Shops}, days={Days}, indexed={Indexed}, dupes={Duplicates}.")]
    private static partial void LogRebuildCompleted(
        ILogger logger,
        DateOnly fromDay,
        DateOnly toDay,
        int shops,
        int days,
        int indexed,
        int duplicates);
#pragma warning restore IB1004
}

internal sealed class DisabledAuditTableRebuilder : IAuditTableRebuilder
{
    public Task<AuditTableRebuildResult> RebuildAsync(
        Guid? shopId,
        DateOnly fromUtcDay,
        DateOnly toUtcDay,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AuditTableRebuildResult(0, 0, 0, 0));
}
