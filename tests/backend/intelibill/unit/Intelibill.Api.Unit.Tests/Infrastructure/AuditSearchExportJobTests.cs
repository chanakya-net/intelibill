using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using ErrorOr;
using Intelibill.Api.Controllers;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Audit.Queries.ListRecentAuditEvents;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Audit;
using Intelibill.Infrastructure.Services.Exports.Streaming;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed class AuditSearchExportJobTests
#pragma warning restore CA1506
{
    private static readonly Guid ShopA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ShopB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OwnerA = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid OwnerB = Guid.Parse("44444444-4444-4111-8444-444444444444");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ViewRecorder_ThrottlesToOncePerOwnerPerShopPerHourAndReleasesOnFailure()
    {
        var throttle = new AuditLogViewThrottle();
        var context = Substitute.For<IAuditContext>();
        context.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(new AuditActor(AuditActorKind.User, OwnerA, "Owner", null));
        var writer = new AuditEventWriter();
        var outboxWriter = Substitute.For<IAuditOutboxWriter>();

        var sut = new AuditLogViewRecorder(
            throttle,
            context,
            writer,
            outboxWriter,
            NullLogger<AuditLogViewRecorder>.Instance);

        await sut.TryRecordViewAsync(ShopA, OwnerA, Now, CancellationToken.None);
        await sut.TryRecordViewAsync(ShopA, OwnerA, Now.AddMinutes(30), CancellationToken.None);
        await sut.TryRecordViewAsync(ShopA, OwnerA, Now.AddMinutes(59).AddSeconds(59), CancellationToken.None);
        await outboxWriter.Received(1).WriteAsync(
            Arg.Is<SerializedAuditEvent>(
                e => e.ShopId == ShopA && e.PayloadJson.Contains(AuditActions.AuditLogViewed, StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());

        // After 1 hour -> records again.
        await sut.TryRecordViewAsync(ShopA, OwnerA, Now.AddHours(1), CancellationToken.None);
        await outboxWriter.Received(2).WriteAsync(Arg.Any<SerializedAuditEvent>(), Arg.Any<CancellationToken>());

        // Different owner or different shop is tracked independently.
        await sut.TryRecordViewAsync(ShopA, OwnerB, Now.AddMinutes(5), CancellationToken.None);
        await sut.TryRecordViewAsync(ShopB, OwnerA, Now.AddMinutes(5), CancellationToken.None);
        await outboxWriter.Received(4).WriteAsync(Arg.Any<SerializedAuditEvent>(), Arg.Any<CancellationToken>());

        // Write failure releases the throttle slot so the next view can record.
        var failingWriter = Substitute.For<IAuditOutboxWriter>();
        var calls = 0;
        failingWriter.WriteAsync(Arg.Any<SerializedAuditEvent>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls++;
                return calls == 1
                    ? Task.FromException(new InvalidOperationException("transient"))
                    : Task.CompletedTask;
            });

        var retrySut = new AuditLogViewRecorder(
            new AuditLogViewThrottle(),
            context,
            writer,
            failingWriter,
            NullLogger<AuditLogViewRecorder>.Instance);

        await retrySut.TryRecordViewAsync(ShopA, OwnerA, Now, CancellationToken.None);
        await retrySut.TryRecordViewAsync(ShopA, OwnerA, Now.AddSeconds(10), CancellationToken.None);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task TableQueryService_BuildsSafeODataFilterAndSkipsMissingDailyTable404()
    {
        var filter = new AuditEventFilter(
            Now.AddDays(-1),
            Now,
            Action: "Item.Updated",
            EntityType: "Item",
            EntityId: "O'Reilly-1",
            ActorUserId: OwnerA);

        var initialOData = AuditTableQueryFilter.BuildODataFilter(ShopA, filter, afterRowKey: null);
        Assert.Contains($"PartitionKey eq '{ShopA:N}'", initialOData, StringComparison.Ordinal);
        Assert.Contains("RowKey ge '", initialOData, StringComparison.Ordinal);
        Assert.Contains("RowKey le '", initialOData, StringComparison.Ordinal);
        Assert.Contains("Action eq 'Item.Updated'", initialOData, StringComparison.Ordinal);
        Assert.Contains("EntityId eq 'O''Reilly-1'", initialOData, StringComparison.Ordinal);
        Assert.Contains($"ActorUserId eq '{OwnerA:D}'", initialOData, StringComparison.Ordinal);

        var pagedOData = AuditTableQueryFilter.BuildODataFilter(ShopA, filter, afterRowKey: "2519000000000000000_abcd");
        Assert.Contains("RowKey gt '2519000000000000000_abcd'", pagedOData, StringComparison.Ordinal);
        Assert.DoesNotContain("RowKey ge '", pagedOData, StringComparison.Ordinal);

        // 404 TableNotFound returns an empty page gracefully.
        var serviceClient = Substitute.For<TableServiceClient>();
        var tableClient = Substitute.For<TableClient>();
        serviceClient.GetTableClient("audit20261208").Returns(tableClient);
        tableClient.QueryAsync<TableEntity>(
                Arg.Any<string>(),
                Arg.Any<int?>(),
                Arg.Any<IEnumerable<string>?>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => throw new RequestFailedException(404, "TableNotFound", "TableNotFound", null));

        var sut = new AuditTableQueryService(serviceClient, "audit");
        var page = await sut.QueryDayAsync(ShopA, new DateOnly(2026, 12, 8), filter, null, 20, CancellationToken.None);

        Assert.Empty(page.Rows);
        Assert.False(page.HasMoreInDay);
    }

    [Fact]
    public async Task TableRebuilder_DecompressesMultiMemberGzipDeduplicatesAndIndexesBatches()
    {
        var day = new DateOnly(2026, 12, 8);
        var ev1 = BuildEventLine(ShopA, Now.AddMinutes(-10), OwnerA, "Sale.Recorded", "Sale", "sale-1");
        var ev2 = BuildEventLine(ShopA, Now.AddMinutes(-5), OwnerA, "Sale.Cancelled", "Sale", "sale-2");

        // Simulate multi-member gzip blob with a duplicate of ev1 in member 2 (crash before delete).
        var member1 = AuditBlobFormat.CompressInGzipMembers([ev1.Line]);
        var member2 = AuditBlobFormat.CompressInGzipMembers([ev1.Line, ev2.Line]);
        using var blobBytes = new MemoryStream();
        foreach (var chunk in member1.Concat(member2))
        {
            blobBytes.Write(chunk);
        }

        blobBytes.Position = 0;
        var decompressed = AuditBlobFormat.DecompressGzipMembers(blobBytes);
        Assert.Equal(3, decompressed.Count);

        var blobReader = new InMemoryAuditBlobReader();
        blobReader.AddDay(ShopA, day, decompressed);

        var indexedBatches = new List<IReadOnlyList<AuditOutboxItem>>();
        var searchIndex = Substitute.For<IAuditSearchIndex>();
        searchIndex.IndexBatchAsync(ShopA, day, Arg.Any<IReadOnlyList<AuditOutboxItem>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                indexedBatches.Add(call.ArgAt<IReadOnlyList<AuditOutboxItem>>(2).ToList());
                return Task.CompletedTask;
            });

        var sut = new AuditTableRebuilder(blobReader, searchIndex, NullLogger<AuditTableRebuilder>.Instance);
        var result = await sut.RebuildAsync(shopId: null, day, day, CancellationToken.None);

        Assert.Equal(1, result.ShopsProcessed);
        Assert.Equal(1, result.DaysProcessed);
        Assert.Equal(2, result.EventsIndexed);
        Assert.Equal(1, result.DuplicateEventsSkipped);
        var batch = Assert.Single(indexedBatches);
        Assert.Equal([ev1.Id, ev2.Id], batch.Select(x => x.EventId).ToArray());
    }

    [Fact]
    public async Task AuditSearchProducer_ScansMultiDayMultiMemberBlobsFiltersDeduplicatesAndWritesZipCsvAndNdjson()
    {
        var day1 = new DateOnly(2026, 11, 1);
        // The second day is missing (404).
        var day3 = new DateOnly(2026, 11, 3);

        var t1 = new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        var t3 = new DateTimeOffset(2026, 11, 3, 14, 0, 0, TimeSpan.Zero);

        var matching1 = BuildEventLine(ShopA, t1, OwnerA, "Sale.Cancelled", "Sale", "INV, \"1\"");
        var wrongAction = BuildEventLine(ShopA, t2, OwnerA, "Item.Updated", "Item", "item-1");
        var matching2 = BuildEventLine(ShopA, t3, OwnerA, "Sale.Cancelled", "Sale", "INV-2");

        // Multi-member gzip round-trip for day 1 including duplicate matching1.
        var day1Lines = RoundTripMultiMemberGzip([matching1.Line], [matching1.Line, wrongAction.Line]);
        var day3Lines = RoundTripMultiMemberGzip([matching2.Line]);

        var blobReader = new InMemoryAuditBlobReader();
        blobReader.AddDay(ShopA, day1, day1Lines);
        blobReader.AddDay(ShopA, day3, day3Lines);

        var storageOptions = Microsoft.Extensions.Options.Options.Create(new FileStorageOptions
        {
            TempDirectory = Path.Combine(Path.GetTempPath(), $"audit-search-test-{Guid.NewGuid():N}"),
        });

        var sut = new AuditSearchExportStreamingProducer(blobReader, storageOptions);
        var parametersJson = $$"""
            {
              "from": "2026-11-01T00:00:00.000Z",
              "to": "2026-11-03T23:59:59.999Z",
              "action": "Sale.Cancelled",
              "actorUserId": "{{OwnerA:D}}"
            }
            """;

        using var zipStream = new MemoryStream();
        var result = await sut.ProduceAsync(
            new ExportJobExecutionContext(Guid.NewGuid(), ShopA, OwnerA, ExportJobKind.AuditSearch, parametersJson, Now),
            zipStream,
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("application/zip", result.Value.ContentType);
        Assert.EndsWith(".zip", result.Value.FileName, StringComparison.Ordinal);

        using var metadataDoc = JsonDocument.Parse(result.Value.ResultMetadataJson!);
        Assert.Equal(2, metadataDoc.RootElement.GetProperty("eventCount").GetInt32());
        Assert.Equal(3, metadataDoc.RootElement.GetProperty("daysScanned").GetInt32());
        Assert.Equal(1, metadataDoc.RootElement.GetProperty("duplicateEventsSkipped").GetInt32());

        zipStream.Position = 0;
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var ndjsonEntry = archive.GetEntry("audit-events.ndjson");
        var csvEntry = archive.GetEntry("audit-events.csv");
        Assert.NotNull(ndjsonEntry);
        Assert.NotNull(csvEntry);

        string ndjsonText;
        using (var reader = new StreamReader(ndjsonEntry.Open(), Encoding.UTF8))
        {
            ndjsonText = await reader.ReadToEndAsync();
        }

        var ndjsonLines = ndjsonText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, ndjsonLines.Length);
        Assert.Contains(matching1.Id.ToString("D"), ndjsonLines[0], StringComparison.Ordinal);
        Assert.Contains(matching2.Id.ToString("D"), ndjsonLines[1], StringComparison.Ordinal);

        string csvText;
        using (var reader = new StreamReader(csvEntry.Open(), Encoding.UTF8))
        {
            csvText = await reader.ReadToEndAsync();
        }

        await AssertExportedAuditCsvAsync(sut, csvText);
    }

    private static async Task AssertExportedAuditCsvAsync(AuditSearchExportStreamingProducer sut, string csvText)
    {
        var csvLines = csvText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, csvLines.Length);
        Assert.StartsWith("occurredAt,id,action,category,", csvLines[0], StringComparison.Ordinal);
        // RFC 4180 escaping of comma and quotes in entityId: "INV, ""1"""
        Assert.Contains("\"INV, \"\"1\"\"\"", csvLines[1], StringComparison.Ordinal);

        // Verify explicit >366 days is rejected with Audit.SearchRangeTooLarge.
        using var rejectedStream = new MemoryStream();
        var tooLarge = await sut.ProduceAsync(
            new ExportJobExecutionContext(
                Guid.NewGuid(),
                ShopA,
                OwnerA,
                ExportJobKind.AuditSearch,
                """{"from":"2025-01-01T00:00:00.000Z","to":"2026-01-03T00:00:00.000Z"}""",
                Now),
            rejectedStream,
            CancellationToken.None);
        Assert.True(tooLarge.IsError);
        Assert.Equal(Errors.Audit.SearchRangeTooLarge.Code, tooLarge.FirstError.Code);

        // Verify explicit CSV-only and NDJSON-only formats.
        using var csvOnlyStream = new MemoryStream();
        var csvOnly = await sut.ProduceAsync(
            new ExportJobExecutionContext(
                Guid.NewGuid(),
                ShopA,
                OwnerA,
                ExportJobKind.AuditSearch,
                """{"from":"2026-11-01","to":"2026-11-01","format":"csv"}""",
                Now),
            csvOnlyStream,
            CancellationToken.None);
        Assert.False(csvOnly.IsError);
        Assert.Equal("text/csv; charset=utf-8", csvOnly.Value.ContentType);

        using var ndjsonOnlyStream = new MemoryStream();
        var ndjsonOnly = await sut.ProduceAsync(
            new ExportJobExecutionContext(
                Guid.NewGuid(),
                ShopA,
                OwnerA,
                ExportJobKind.AuditSearch,
                """{"from":"2026-11-03","to":"2026-11-03","format":"ndjson"}""",
                Now),
            ndjsonOnlyStream,
            CancellationToken.None);
        Assert.False(ndjsonOnly.IsError);
        Assert.Equal("application/x-ndjson", ndjsonOnly.Value.ContentType);
    }

    [Fact]
    public async Task AuditController_HasOwnerOnlyAndHistoryAttributesAndForwardsQueryParameters()
    {
        var controllerType = typeof(AuditController);
        var authorize = controllerType.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal("OwnerOnly", authorize.Policy);

        var listMethod = controllerType.GetMethod(nameof(AuditController.ListEvents));
        Assert.NotNull(listMethod);
        Assert.Equal(LicenceAction.History, listMethod.GetCustomAttribute<LicenceActionAttribute>()?.Action);

        var rebuildMethod = controllerType.GetMethod(nameof(AuditController.RebuildTables));
        Assert.NotNull(rebuildMethod);
        Assert.Equal(LicenceAction.History, rebuildMethod.GetCustomAttribute<LicenceActionAttribute>()?.Action);

        var bus = Substitute.For<IMessageBus>();
        var expected = new ListAuditEventsResponse([], null, 7);
        bus.InvokeAsync<ErrorOr<ListAuditEventsResponse>>(Arg.Any<ListRecentAuditEventsQuery>(), Arg.Any<CancellationToken>())
            .Returns(expected);

        var controller = new AuditController(bus)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(
                        new System.Security.Claims.ClaimsIdentity(
                        [
                            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, OwnerA.ToString("D")),
                            new System.Security.Claims.Claim("active_shop_id", ShopA.ToString("D")),
                            new System.Security.Claims.Claim("active_shop_role", "Owner"),
                        ],
                        "test")),
                },
            },
        };

        var result = await controller.ListEvents(
            from: Now.AddDays(-2),
            to: Now,
            action: "Sale.Cancelled",
            entityType: "Sale",
            entityId: "sale-1",
            actorUserId: OwnerA,
            cursor: null,
            limit: 25,
            cancellationToken: CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(expected, ok.Value);
    }

    private static (Guid Id, string Line) BuildEventLine(
        Guid shopId,
        DateTimeOffset occurredAt,
        Guid actorUserId,
        string action,
        string entityType,
        string entityId)
    {
        var writer = new AuditEventWriter();
        var ctx = Substitute.For<IAuditContext>();
        ctx.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(new AuditActor(AuditActorKind.User, actorUserId, "Owner", null));
        var serialized = writer.Write(
            new StagedAuditEvent(shopId, action, AuditCategory.Fact, new AuditEntityRef(entityType, entityId)),
            ctx,
            occurredAt);
        return (serialized.EventId, serialized.PayloadJson);
    }

    private static IReadOnlyList<string> RoundTripMultiMemberGzip(params IReadOnlyList<string>[] members)
    {
        using var combined = new MemoryStream();
        foreach (var member in members)
        {
            foreach (var chunk in AuditBlobFormat.CompressInGzipMembers(member))
            {
                combined.Write(chunk);
            }
        }

        combined.Position = 0;
        return AuditBlobFormat.DecompressGzipMembers(combined);
    }

    private sealed class InMemoryAuditBlobReader : IAuditBlobReader
    {
        private readonly Dictionary<(Guid ShopId, DateOnly Day), IReadOnlyList<string>> _days = [];

        public void AddDay(Guid shopId, DateOnly day, IReadOnlyList<string> lines) =>
            _days[(shopId, day)] = lines;

        public async IAsyncEnumerable<string> ReadDayLinesAsync(
            Guid shopId,
            DateOnly utcDay,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            if (!_days.TryGetValue((shopId, utcDay), out var lines))
            {
                yield break;
            }

            foreach (var line in lines)
            {
                yield return line;
            }
        }

        public Task<IReadOnlyList<Guid>> ListShopsForDayAsync(
            DateOnly utcDay,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<Guid> shops = _days.Keys
                .Where(k => k.Day == utcDay)
                .Select(k => k.ShopId)
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
            return Task.FromResult(shops);
        }
    }
}
