namespace Intelibill.Application.Common.Audit;

public interface IAuditReadConfiguration
{
    int SearchWindowDays { get; }

    bool IsArchiveEnabled { get; }
}

public interface IAuditOutboxReader
{
    /// <summary>
    /// Reads pending outbox rows for <paramref name="shopId"/> under RLS ordered by <c>id</c> descending.
    /// When <paramref name="beforeId"/> is supplied, only rows with <c>id &lt; beforeId</c> are returned.
    /// </summary>
    Task<IReadOnlyList<AuditOutboxItem>> ReadPendingDescendingAsync(
        Guid shopId,
        long? beforeId,
        int maxRows,
        CancellationToken cancellationToken = default);
}

public sealed record AuditTableRow(
    string RowKey,
    DateTimeOffset OccurredAt,
    string Payload);

public sealed record AuditTableDayPage(
    IReadOnlyList<AuditTableRow> Rows,
    bool HasMoreInDay);

public interface IAuditTableQueryService
{
    Task<AuditTableDayPage> QueryDayAsync(
        Guid shopId,
        DateOnly utcDay,
        AuditEventFilter filter,
        string? afterRowKey,
        int limit,
        CancellationToken cancellationToken = default);
}

public interface IAuditBlobReader
{
    /// <summary>
    /// Streams decompressed NDJSON lines from all gzip members of a shop's daily append blob.
    /// Yields no lines when the blob does not exist (404).
    /// </summary>
    IAsyncEnumerable<string> ReadDayLinesAsync(
        Guid shopId,
        DateOnly utcDay,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists distinct shop IDs that have an audit blob for <paramref name="utcDay"/>.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListShopsForDayAsync(
        DateOnly utcDay,
        CancellationToken cancellationToken = default);
}

public sealed record AuditTableRebuildResult(
    int ShopsProcessed,
    int DaysProcessed,
    int EventsIndexed,
    int DuplicateEventsSkipped);

public interface IAuditTableRebuilder
{
    Task<AuditTableRebuildResult> RebuildAsync(
        Guid? shopId,
        DateOnly fromUtcDay,
        DateOnly toUtcDay,
        CancellationToken cancellationToken = default);
}

public interface IAuditLogViewRecorder
{
    /// <summary>
    /// Records an <see cref="AuditActions.AuditLogViewed"/> event at most once per owner per shop per hour.
    /// </summary>
    Task TryRecordViewAsync(
        Guid shopId,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
}
