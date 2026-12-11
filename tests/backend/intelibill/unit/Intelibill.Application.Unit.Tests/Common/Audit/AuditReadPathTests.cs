using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Audit.Commands.RebuildAuditTable;
using Intelibill.Application.Features.Audit.Queries.ListRecentAuditEvents;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Common.Audit;

public sealed class AuditReadPathTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OwnerId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ManagerId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions CamelCaseJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IAuditOutboxReader _outboxReader = Substitute.For<IAuditOutboxReader>();
    private readonly IAuditTableQueryService _tableQuery = Substitute.For<IAuditTableQueryService>();
    private readonly IAuditReadConfiguration _readConfig = Substitute.For<IAuditReadConfiguration>();
    private readonly IAuditLogViewRecorder _viewRecorder = Substitute.For<IAuditLogViewRecorder>();
    private readonly IAuditTableRebuilder _rebuilder = Substitute.For<IAuditTableRebuilder>();
    private readonly FixedTimeProvider _clock = new(Now);

    public AuditReadPathTests()
    {
        _shopRepository.GetActiveRoleAsync(OwnerId, ShopId, Arg.Any<CancellationToken>())
            .Returns(ShopRole.Owner);
        _shopRepository.GetActiveRoleAsync(ManagerId, ShopId, Arg.Any<CancellationToken>())
            .Returns(ShopRole.Manager);
        _readConfig.SearchWindowDays.Returns(7);
        _readConfig.IsArchiveEnabled.Returns(true);
        _outboxReader.ReadPendingDescendingAsync(
                Arg.Any<Guid>(),
                Arg.Any<long?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns([]);
        _tableQuery.QueryDayAsync(
                Arg.Any<Guid>(),
                Arg.Any<DateOnly>(),
                Arg.Any<AuditEventFilter>(),
                Arg.Any<string?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(new AuditTableDayPage([], HasMoreInDay: false));
    }

    [Fact]
    public void Cursor_RoundTripsBothPhasesNeverEmbedsShopIdAndRejectsInvalidInputs()
    {
        var outboxCursor = AuditCursor.ForOutbox(42);
        var encodedOutbox = outboxCursor.Encode();
        var decodedJson = DecodeBase64Url(encodedOutbox);

        Assert.DoesNotContain(ShopId.ToString("D"), decodedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ShopId.ToString("N"), decodedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("partitionKey", decodedJson, StringComparison.OrdinalIgnoreCase);
        Assert.True(AuditCursor.TryParse(encodedOutbox, out var parsedOutbox));
        Assert.Equal(outboxCursor, parsedOutbox);

        var tableCursor = AuditCursor.ForTable(new DateOnly(2026, 12, 8), "2519000000000000000_abcd");
        var encodedTable = tableCursor.Encode();
        Assert.True(AuditCursor.TryParse(encodedTable, out var parsedTable));
        Assert.Equal(tableCursor, parsedTable);

        var tableStartCursor = AuditCursor.ForTable(new DateOnly(2026, 12, 8));
        Assert.True(AuditCursor.TryParse(tableStartCursor.Encode(), out var parsedTableStart));
        Assert.Equal(tableStartCursor, parsedTableStart);

        Assert.False(AuditCursor.TryParse(null, out _));
        Assert.False(AuditCursor.TryParse("not-valid-base64!!!", out _));
        Assert.False(AuditCursor.TryParse(EncodeRaw("""{"phase":"outbox","outboxBeforeId":0}"""), out _));
        Assert.False(AuditCursor.TryParse(EncodeRaw("""{"phase":"outbox","outboxBeforeId":5,"day":"2026-12-08"}"""), out _));
        Assert.False(AuditCursor.TryParse(EncodeRaw("""{"phase":"table"}"""), out _));
        Assert.False(AuditCursor.TryParse(EncodeRaw("""{"phase":"table","day":"2026-12-08","outboxBeforeId":1}"""), out _));
        Assert.False(AuditCursor.TryParse(EncodeRaw("""{"phase":"unknown"}"""), out _));
        Assert.False(AuditCursor.TryParse(new string('a', 600), out _));
    }

    [Fact]
    public void EventParserAndResponseJson_MatchFrontendAuditContract()
    {
        var writer = new AuditEventWriter();
        var ctx = Substitute.For<IAuditContext>();
        ctx.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(new AuditActor(AuditActorKind.User, OwnerId, "Owner", null));
        ctx.TraceId.Returns("4bf92f3577b34da6a3ce929d0e0e4736");

        var serialized = writer.Write(
            new StagedAuditEvent(
                ShopId,
                "Item.Updated",
                AuditCategory.Change,
                new AuditEntityRef("Item", "item-42"),
                Changes:
                [
                    new AuditFieldChange("SalesPrice", "100.00", "90.00"),
                    new AuditFieldChange("Phone", "9999999999", "8888888888", ChangedOnly: true),
                ],
                Summary: new Dictionary<string, string?> { ["sku"] = "SKU-42" },
                Context: new Dictionary<string, string?> { ["source"] = "web" }),
            ctx,
            Now);

        Assert.True(AuditEventParser.TryParse(serialized.PayloadJson, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal(serialized.EventId, parsed.EventId);
        Assert.Equal(1, parsed.Dto.V);
        Assert.Equal("Item.Updated", parsed.Dto.Action);
        Assert.Equal("Change", parsed.Dto.Category);
        Assert.Equal(OwnerId.ToString("D"), parsed.Dto.Actor.UserId);
        Assert.Equal("Owner", parsed.Dto.Actor.Role);
        Assert.Equal(2, parsed.Dto.Changes!.Count);
        Assert.Equal("100.00", parsed.Dto.Changes[0].From);
        Assert.Equal("90.00", parsed.Dto.Changes[0].To);
        Assert.Null(parsed.Dto.Changes[0].Changed);
        Assert.True(parsed.Dto.Changes[1].Changed);
        Assert.Null(parsed.Dto.Changes[1].From);

        var response = new ListAuditEventsResponse([parsed.Dto], "cursor-1", 7);
        var json = JsonSerializer.Serialize(response, CamelCaseJson);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("items", out var items));
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal("cursor-1", doc.RootElement.GetProperty("nextCursor").GetString());
        Assert.Equal(7, doc.RootElement.GetProperty("searchWindowDays").GetInt32());
    }

    [Fact]
    public async Task ListHandler_PagesThroughMoreThanLimitPendingOutboxRowsWithoutSkippingAny()
    {
        var pending = Enumerable.Range(1, 7)
            .Select(i => MakeOutboxItem(i, Now.AddMinutes(-10 + i), "Item.Updated", $"item-{i}"))
            .OrderByDescending(e => e.Id)
            .ToList();

        _outboxReader.ReadPendingDescendingAsync(
                ShopId,
                Arg.Any<long?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var beforeId = call.ArgAt<long?>(1);
                var max = call.ArgAt<int>(2);
                var filtered = beforeId.HasValue
                    ? pending.Where(row => row.Id < beforeId.Value)
                    : pending;
                return filtered.Take(max).ToList();
            });

        var sut = CreateListSut();
        var collectedIds = new List<string>();
        string? cursor = null;

        for (var page = 0; page < 4; page++)
        {
            var result = await sut.HandleAsync(
                new ListRecentAuditEventsQuery(ShopId, OwnerId, Cursor: cursor, Limit: 3),
                CancellationToken.None);

            Assert.False(result.IsError);
            collectedIds.AddRange(result.Value.Items.Select(i => i.Entity.Id));
            cursor = result.Value.NextCursor;
            if (cursor is null)
            {
                break;
            }
        }

        Assert.Equal(["item-7", "item-6", "item-5", "item-4", "item-3", "item-2", "item-1"], collectedIds);
        Assert.Null(cursor);
    }

    [Fact]
    public async Task ListHandler_OutboxToTableTransition_DoesNotSkipShippedNewerEventWhenOlderOutboxRowCommitsLate()
    {
        // §10 MVCC scenario:
        // Tx A took occurredAt=10:00:01 (id=100) and committed late -> still pending in outbox.
        // Tx B took occurredAt=10:00:02 (id=101) and committed early -> already shipped to Table!
        var timeA = new DateTimeOffset(2026, 12, 8, 10, 0, 1, TimeSpan.Zero);
        var timeB = new DateTimeOffset(2026, 12, 8, 10, 0, 2, TimeSpan.Zero);
        var itemA = MakeOutboxItem(100, timeA, "Sale.Recorded", "sale-A");
        var itemB = MakeOutboxItem(101, timeB, "Sale.Recorded", "sale-B");
        var rowKeyB = BuildRowKey(timeB, itemB.EventId);

        _outboxReader.ReadPendingDescendingAsync(
                ShopId,
                Arg.Any<long?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<long?>(1) is null ? [itemA] : []);

        var tableDay = new DateOnly(2026, 12, 8);
        _tableQuery.QueryDayAsync(
                ShopId,
                tableDay,
                Arg.Any<AuditEventFilter>(),
                Arg.Any<string?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var afterRowKey = call.ArgAt<string?>(3);
                // If the handler wrongly started Table phase after itemA's RowKey, rowKeyB (< rowKeyA) would be skipped!
                var matches = afterRowKey is null || string.CompareOrdinal(rowKeyB, afterRowKey) > 0;
                return matches
                    ? new AuditTableDayPage([new AuditTableRow(rowKeyB, timeB, itemB.Payload)], HasMoreInDay: false)
                    : new AuditTableDayPage([], HasMoreInDay: false);
            });

        var sut = CreateListSut();

        // Case 1: single page (limit = 10) merges both, sorted newest-first (B then A).
        var singlePage = await sut.HandleAsync(
            new ListRecentAuditEventsQuery(ShopId, OwnerId, From: timeA.AddMinutes(-5), To: timeB.AddMinutes(5), Limit: 10),
            CancellationToken.None);
        Assert.False(singlePage.IsError);
        Assert.Equal(["sale-B", "sale-A"], singlePage.Value.Items.Select(i => i.Entity.Id).ToArray());

        // Case 2: limit = 1 forces Outbox -> Table cursor transition; page 2 starts at `to` (afterRowKey = null) and finds B!
        var page1 = await sut.HandleAsync(
            new ListRecentAuditEventsQuery(ShopId, OwnerId, From: timeA.AddMinutes(-5), To: timeB.AddMinutes(5), Limit: 1),
            CancellationToken.None);
        Assert.False(page1.IsError);
        Assert.Equal(["sale-A"], page1.Value.Items.Select(i => i.Entity.Id).ToArray());
        Assert.NotNull(page1.Value.NextCursor);
        Assert.True(AuditCursor.TryParse(page1.Value.NextCursor, out var transitionCursor));
        Assert.Equal(AuditCursorPhase.Table, transitionCursor!.Phase);
        Assert.Null(transitionCursor.AfterRowKey);

        var page2 = await sut.HandleAsync(
            new ListRecentAuditEventsQuery(
                ShopId,
                OwnerId,
                From: timeA.AddMinutes(-5),
                To: timeB.AddMinutes(5),
                Cursor: page1.Value.NextCursor,
                Limit: 1),
            CancellationToken.None);
        Assert.False(page2.IsError);
        Assert.Equal(["sale-B"], page2.Value.Items.Select(i => i.Entity.Id).ToArray());
    }

    [Fact]
    public async Task ListHandler_DeduplicatesOverlappingOutboxAndTableEventAndFillsRemainingSlots()
    {
        var t3 = Now.AddMinutes(-1);
        var t2 = Now.AddMinutes(-2);
        var t1 = Now.AddMinutes(-3);
        var overlap = MakeOutboxItem(10, t3, "Item.Updated", "item-overlap");
        var tableOnly1 = MakeOutboxItem(9, t2, "Item.Updated", "item-table-1");
        var tableOnly2 = MakeOutboxItem(8, t1, "Item.Updated", "item-table-2");

        var tableRows = new[]
        {
            new AuditTableRow(BuildRowKey(t3, overlap.EventId), t3, overlap.Payload),
            new AuditTableRow(BuildRowKey(t2, tableOnly1.EventId), t2, tableOnly1.Payload),
            new AuditTableRow(BuildRowKey(t1, tableOnly2.EventId), t1, tableOnly2.Payload),
        };

        _outboxReader.ReadPendingDescendingAsync(
                ShopId,
                Arg.Any<long?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns([overlap]);

        _tableQuery.QueryDayAsync(
                ShopId,
                DateOnly.FromDateTime(Now.UtcDateTime),
                Arg.Any<AuditEventFilter>(),
                Arg.Any<string?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var afterRowKey = call.ArgAt<string?>(3);
                var limit = call.ArgAt<int>(4);
                var eligible = afterRowKey is null
                    ? tableRows
                    : tableRows.Where(r => string.CompareOrdinal(r.RowKey, afterRowKey) > 0).ToArray();
                return new AuditTableDayPage(eligible.Take(limit).ToList(), HasMoreInDay: eligible.Length > limit);
            });

        var sut = CreateListSut();
        var result = await sut.HandleAsync(
            new ListRecentAuditEventsQuery(ShopId, OwnerId, From: Now.AddHours(-1), To: Now, Limit: 2),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(["item-overlap", "item-table-1"], result.Value.Items.Select(i => i.Entity.Id).ToArray());
        Assert.NotNull(result.Value.NextCursor);
    }

    [Fact]
    public async Task ListHandler_EnforcesWindowExceededOwnerOnlyDisabledProviderAndRecordsView()
    {
        var sut = CreateListSut();

        // Outside 7-day search window -> Audit.WindowExceeded.
        var tooOld = await sut.HandleAsync(
            new ListRecentAuditEventsQuery(ShopId, OwnerId, From: Now.AddDays(-8), To: Now),
            CancellationToken.None);
        Assert.True(tooOld.IsError);
        Assert.Equal(Errors.Audit.WindowExceeded.Code, tooOld.FirstError.Code);

        // Manager caller -> Audit.OwnerOnly (Forbidden).
        var managerResult = await sut.HandleAsync(
            new ListRecentAuditEventsQuery(ShopId, ManagerId),
            CancellationToken.None);
        Assert.True(managerResult.IsError);
        Assert.Equal(Errors.Audit.OwnerOnly.Code, managerResult.FirstError.Code);
        Assert.Equal(ErrorType.Forbidden, managerResult.FirstError.Type);

        // Disabled archive provider still returns pending outbox rows without querying Table.
        _readConfig.IsArchiveEnabled.Returns(false);
        var pending = MakeOutboxItem(1, Now.AddMinutes(-1), "ExportJob.Requested", "job-1");
        _outboxReader.ReadPendingDescendingAsync(
                ShopId,
                Arg.Any<long?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns([pending]);

        var disabledResult = await sut.HandleAsync(
            new ListRecentAuditEventsQuery(ShopId, OwnerId, Limit: 1),
            CancellationToken.None);

        Assert.False(disabledResult.IsError);
        Assert.Single(disabledResult.Value.Items);
        Assert.Null(disabledResult.Value.NextCursor);
        await _tableQuery.DidNotReceive().QueryDayAsync(
            Arg.Any<Guid>(),
            Arg.Any<DateOnly>(),
            Arg.Any<AuditEventFilter>(),
            Arg.Any<string?>(),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
        await _viewRecorder.Received(1).TryRecordViewAsync(ShopId, OwnerId, Now, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RebuildCommand_ValidatesAuthorizesAndDelegatesToRebuilder()
    {
        var validator = new RebuildAuditTableCommandValidator();
        Assert.False(
            validator.Validate(new RebuildAuditTableCommand(ShopId, new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 7))).IsValid);
        Assert.False(
            validator.Validate(new RebuildAuditTableCommand(ShopId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 9))).IsValid);
        Assert.True(
            validator.Validate(
                new RebuildAuditTableCommand(ShopId, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 8), OwnerId)).IsValid);

        var handler = new RebuildAuditTableCommandHandler(_shopRepository, _rebuilder, _readConfig);

        var managerDenied = await handler.HandleAsync(
            new RebuildAuditTableCommand(ShopId, new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 8), ManagerId),
            CancellationToken.None);
        Assert.Equal(Errors.Audit.OwnerOnly.Code, managerDenied.FirstError.Code);

        var expected = new AuditTableRebuildResult(1, 2, 15, 2);
        _rebuilder.RebuildAsync(ShopId, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 8), Arg.Any<CancellationToken>())
            .Returns(expected);

        var ownerResult = await handler.HandleAsync(
            new RebuildAuditTableCommand(ShopId, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 8), OwnerId),
            CancellationToken.None);
        Assert.False(ownerResult.IsError);
        Assert.Equal(expected, ownerResult.Value);

        _readConfig.IsArchiveEnabled.Returns(false);
        var disabled = await handler.HandleAsync(
            new RebuildAuditTableCommand(ShopId, new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 8), OwnerId),
            CancellationToken.None);
        Assert.Equal(Errors.Audit.ArchiveNotConfigured.Code, disabled.FirstError.Code);
    }

    private ListRecentAuditEventsQueryHandler CreateListSut() => new(
        _shopRepository,
        _outboxReader,
        _tableQuery,
        _readConfig,
        _viewRecorder,
        _clock);

    private static AuditOutboxItem MakeOutboxItem(long id, DateTimeOffset occurredAt, string action, string entityId)
    {
        var eventId = Guid.CreateVersion7(occurredAt);
        var payload =
            $"{{\"v\":1,\"id\":\"{eventId:D}\",\"shopId\":\"{ShopId:D}\",\"occurredAt\":\"{occurredAt:O}\"," +
            $"\"actor\":{{\"kind\":\"User\",\"userId\":\"{OwnerId:D}\",\"role\":\"Owner\",\"deviceId\":null}}," +
            $"\"action\":\"{action}\",\"category\":\"Fact\",\"entity\":{{\"type\":\"Sale\",\"id\":\"{entityId}\"}}," +
            $"\"traceId\":null}}";
        return new AuditOutboxItem(id, eventId, ShopId, occurredAt, payload);
    }

    private static string BuildRowKey(DateTimeOffset occurredAt, Guid eventId) =>
        $"{(DateTime.MaxValue.Ticks - occurredAt.UtcDateTime.Ticks):D19}_{eventId:N}";

    private static string EncodeRaw(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static string DecodeBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        if (padded.Length % 4 != 0)
        {
            padded = padded.PadRight(padded.Length + (4 - (padded.Length % 4)), '=');
        }

        return Encoding.UTF8.GetString(Convert.FromBase64String(padded));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
