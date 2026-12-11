using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Audit.Queries.ListRecentAuditEvents;

public sealed class ListRecentAuditEventsQueryHandler(
    IShopRepository shopRepository,
    IAuditOutboxReader outboxReader,
    IAuditTableQueryService tableQueryService,
    IAuditReadConfiguration readConfig,
    IAuditLogViewRecorder viewRecorder,
    TimeProvider clock)
{
    private const int MaxOutboxScanBatches = 50;
    private const int MinOutboxFetchSize = 100;

#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ListAuditEventsResponse>> HandleAsync(
        ListRecentAuditEventsQuery query,
        CancellationToken cancellationToken)
    {
        if (await AuthorizeOwnerAsync(query.ActorUserId, query.ShopId, cancellationToken) is { } denial)
        {
            return denial;
        }

        var now = clock.GetUtcNow();
        var windowDays = readConfig.SearchWindowDays;
        var rangeResult = ResolveRange(query, now, windowDays);
        if (rangeResult.IsError)
        {
            return rangeResult.Errors;
        }

        var cursorResult = ParseCursor(query.Cursor);
        if (cursorResult.IsError)
        {
            return cursorResult.Errors;
        }

        var (effectiveFrom, effectiveTo) = rangeResult.Value;
        var parsedCursor = cursorResult.Value;
        var filter = new AuditEventFilter(
            effectiveFrom,
            effectiveTo,
            TrimOrNull(query.Action),
            TrimOrNull(query.EntityType),
            TrimOrNull(query.EntityId),
            query.FilterActorUserId);

        var (items, nextCursor) = await ReadTwoPhasePageAsync(
            query.ShopId,
            filter,
            parsedCursor,
            query.Limit,
            cancellationToken);

        await viewRecorder.TryRecordViewAsync(query.ShopId, query.ActorUserId, now, cancellationToken);

        return new ListAuditEventsResponse(items, nextCursor?.Encode(), windowDays);
    }
#pragma warning restore CA1062

    private async Task<Error?> AuthorizeOwnerAsync(
        Guid actorUserId,
        Guid shopId,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(actorUserId, shopId, cancellationToken);
        return role switch
        {
            ShopRole.Owner => null,
            null => Errors.Shop.MembershipNotFound,
            _ => Errors.Audit.OwnerOnly,
        };
    }

    private static ErrorOr<(DateTimeOffset From, DateTimeOffset To)> ResolveRange(
        ListRecentAuditEventsQuery query,
        DateTimeOffset now,
        int windowDays)
    {
        var windowStart = now.AddDays(-windowDays);
        if (query.From.HasValue && query.From.Value.ToUniversalTime() < windowStart)
        {
            return Errors.Audit.WindowExceeded;
        }

        var effectiveFrom = query.From?.ToUniversalTime() ?? windowStart;
        var effectiveTo = query.To?.ToUniversalTime() ?? now;
        if (effectiveFrom > effectiveTo)
        {
            return Errors.Audit.InvalidDateRange;
        }

        return (effectiveFrom, effectiveTo);
    }

    private static ErrorOr<AuditCursor?> ParseCursor(string? rawCursor)
    {
        if (string.IsNullOrWhiteSpace(rawCursor))
        {
            return (AuditCursor?)null;
        }

        return AuditCursor.TryParse(rawCursor, out var parsed)
            ? parsed
            : Errors.Audit.InvalidCursor;
    }

    private async Task<(IReadOnlyList<AuditEventDto> Items, AuditCursor? NextCursor)> ReadTwoPhasePageAsync(
        Guid shopId,
        AuditEventFilter filter,
        AuditCursor? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var deduplicator = new AuditEventDeduplicator();
        var collected = new List<ParsedAuditEvent>(limit);
        var page = new AuditPage(limit, deduplicator, collected);
        var fromUtcDay = DateOnly.FromDateTime(filter.From.UtcDateTime);
        var toUtcDay = DateOnly.FromDateTime(filter.To.UtcDateTime);
        AuditCursor? nextCursor = null;

        if (cursor is null || cursor.Phase == AuditCursorPhase.Outbox)
        {
            nextCursor = await ReadOutboxPhaseAsync(
                shopId,
                filter,
                cursor?.OutboxBeforeId,
                toUtcDay,
                page,
                cancellationToken);
        }

        if (nextCursor is null && collected.Count < limit && readConfig.IsArchiveEnabled)
        {
            var startDay = cursor is { Phase: AuditCursorPhase.Table, Day: not null }
                ? cursor.Day.Value
                : toUtcDay;
            var startAfterRowKey = cursor is { Phase: AuditCursorPhase.Table }
                ? cursor.AfterRowKey
                : null;

            nextCursor = await ReadTablePhaseAsync(
                shopId,
                filter,
                new TableWindow(fromUtcDay, toUtcDay, startDay, startAfterRowKey),
                page,
                cancellationToken);
        }

        collected.Sort(CompareEventsDescending);
        var dtos = collected.Select(item => item.Dto).ToArray();
        return (dtos, nextCursor);
    }

    private sealed record AuditPage(int Limit, AuditEventDeduplicator Deduplicator, List<ParsedAuditEvent> Collected);

    private async Task<AuditCursor?> ReadOutboxPhaseAsync(
        Guid shopId,
        AuditEventFilter filter,
        long? beforeId,
        DateOnly toUtcDay,
        AuditPage page,
        CancellationToken cancellationToken)
    {
        var (limit, deduplicator, collected) = page;

        var fetchSize = Math.Max(limit + 1, MinOutboxFetchSize);
        var currentBeforeId = beforeId;
        var outboxExhausted = false;

        for (var batch = 0; batch < MaxOutboxScanBatches; batch++)
        {
            var rows = await outboxReader.ReadPendingDescendingAsync(
                shopId,
                currentBeforeId,
                fetchSize,
                cancellationToken);

            var (cursorForRemaining, lastScannedId) = ProcessOutboxBatch(
                rows,
                filter,
                limit,
                deduplicator,
                collected);

            if (cursorForRemaining is not null)
            {
                return cursorForRemaining;
            }

            if (rows.Count < fetchSize)
            {
                outboxExhausted = true;
                break;
            }

            currentBeforeId = lastScannedId;
        }

        if (!outboxExhausted && currentBeforeId.HasValue)
        {
            return AuditCursor.ForOutbox(currentBeforeId.Value);
        }

        // Outbox is exhausted. If this page is already full, transition the next page to the
        // Table phase starting at the query's `to` boundary (MVCC-safe: never after an outbox row).
        return collected.Count >= limit && readConfig.IsArchiveEnabled
            ? AuditCursor.ForTable(toUtcDay)
            : null;
    }

    private static (AuditCursor? NextOutboxCursor, long? LastScannedId) ProcessOutboxBatch(
        IReadOnlyList<AuditOutboxItem> rows,
        AuditEventFilter filter,
        int limit,
        AuditEventDeduplicator deduplicator,
        List<ParsedAuditEvent> collected)
    {
        long? lastProcessedId = null;
        foreach (var row in rows)
        {
            if (collected.Count >= limit)
            {
                return (AuditCursor.ForOutbox(lastProcessedId ?? (row.Id + 1)), lastProcessedId);
            }

            lastProcessedId = row.Id;
            if (!AuditEventParser.TryParse(row.Payload, out var parsed) || parsed is null)
            {
                continue;
            }

            if (AuditEventParser.Matches(parsed, filter) && deduplicator.TryMarkSeen(parsed.EventId))
            {
                collected.Add(parsed);
            }
        }

        return (null, lastProcessedId);
    }

    private readonly record struct TableWindow(
        DateOnly FromUtcDay,
        DateOnly ToUtcDay,
        DateOnly StartDay,
        string? StartAfterRowKey);

    private async Task<AuditCursor?> ReadTablePhaseAsync(
        Guid shopId,
        AuditEventFilter filter,
        TableWindow tableWindow,
        AuditPage page,
        CancellationToken cancellationToken)
    {
        var (fromUtcDay, toUtcDay, startDay, startAfterRowKey) = tableWindow;
        var (limit, deduplicator, collected) = page;

        var currentDay = startDay > toUtcDay ? toUtcDay : startDay;
        var currentAfterRowKey = startDay > toUtcDay ? null : startAfterRowKey;

        while (currentDay >= fromUtcDay && collected.Count < limit)
        {
            var remaining = limit - collected.Count;
            var dayPage = await tableQueryService.QueryDayAsync(
                shopId,
                currentDay,
                filter,
                currentAfterRowKey,
                remaining,
                cancellationToken);

            var (lastRowKey, stoppedEarly) = ConsumeTableRows(
                dayPage.Rows,
                filter,
                limit,
                deduplicator,
                collected);

            if (collected.Count >= limit)
            {
                return ResolveNextTableCursor(
                    currentDay,
                    fromUtcDay,
                    lastRowKey,
                    stoppedEarly || dayPage.HasMoreInDay);
            }

            if (dayPage.HasMoreInDay && lastRowKey is not null)
            {
                currentAfterRowKey = lastRowKey;
                continue;
            }

            currentDay = currentDay.AddDays(-1);
            currentAfterRowKey = null;
        }

        return null;
    }

    private static (string? LastRowKey, bool StoppedEarly) ConsumeTableRows(
        IReadOnlyList<AuditTableRow> rows,
        AuditEventFilter filter,
        int limit,
        AuditEventDeduplicator deduplicator,
        List<ParsedAuditEvent> collected)
    {
        string? lastRowKey = null;
        foreach (var row in rows)
        {
            if (collected.Count >= limit)
            {
                return (lastRowKey, true);
            }

            lastRowKey = row.RowKey;
            if (!AuditEventParser.TryParse(row.Payload, out var parsed) || parsed is null)
            {
                continue;
            }

            if (AuditEventParser.Matches(parsed, filter) && deduplicator.TryMarkSeen(parsed.EventId))
            {
                collected.Add(parsed);
            }
        }

        return (lastRowKey, false);
    }

    private static AuditCursor? ResolveNextTableCursor(
        DateOnly currentDay,
        DateOnly fromUtcDay,
        string? lastRowKey,
        bool moreInCurrentDay)
    {
        if (moreInCurrentDay && lastRowKey is not null)
        {
            return AuditCursor.ForTable(currentDay, lastRowKey);
        }

        return currentDay > fromUtcDay
            ? AuditCursor.ForTable(currentDay.AddDays(-1))
            : null;
    }

    private static int CompareEventsDescending(ParsedAuditEvent left, ParsedAuditEvent right)
    {
        var timeOrder = right.OccurredAt.CompareTo(left.OccurredAt);
        if (timeOrder != 0)
        {
            return timeOrder;
        }

        return string.CompareOrdinal(right.Dto.Id, left.Dto.Id);
    }

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
