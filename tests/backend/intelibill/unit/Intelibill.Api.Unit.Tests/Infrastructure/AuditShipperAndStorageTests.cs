using System.Diagnostics.Metrics;
using Azure;
using Azure.Data.Tables;
using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Audit;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

public sealed class AuditShipperAndStorageTests
{
    private static readonly Guid ShopA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ShopB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BlobFormat_FormatsPathAndRoundTripsConcatenatedGzipMembers()
    {
        var day = new DateOnly(2026, 12, 8);
        Assert.Equal($"{ShopA:N}/2026/12/08.ndjson.gz", AuditBlobFormat.BlobPath(ShopA, day));

        var member1 = AuditBlobFormat.CompressInGzipMembers(["{\"v\":1,\"id\":\"a\"}", "{\"v\":1,\"id\":\"b\"}"]);
        var member2 = AuditBlobFormat.CompressInGzipMembers(["{\"v\":1,\"id\":\"c\"}"]);

        using var concatenated = new MemoryStream();
        foreach (var chunk in member1.Concat(member2))
        {
            concatenated.Write(chunk);
        }

        concatenated.Position = 0;
        var lines = AuditBlobFormat.DecompressGzipMembers(concatenated);
        Assert.Equal(["{\"v\":1,\"id\":\"a\"}", "{\"v\":1,\"id\":\"b\"}", "{\"v\":1,\"id\":\"c\"}"], lines);
    }

    [Fact]
    public void BlobFormat_SplitsIntoMultipleMembersWhenCompressedChunkExceedsLimit()
    {
        var payloads = Enumerable.Range(0, 20)
            .Select(i => $"{{\"id\":\"{i}\",\"data\":\"{Guid.NewGuid():N}{Guid.NewGuid():N}{Guid.NewGuid():N}\"}}")
            .ToArray();

        var chunks = AuditBlobFormat.CompressInGzipMembers(payloads, maxChunkBytes: 256);

        Assert.True(chunks.Count > 1);
        using var combined = new MemoryStream();
        foreach (var chunk in chunks)
        {
            combined.Write(chunk);
        }

        combined.Position = 0;
        var roundTripped = AuditBlobFormat.DecompressGzipMembers(combined);
        Assert.Equal(payloads, roundTripped);
    }

    [Fact]
    public void TableFormat_OrdersRowKeysNewestFirstAndPartitionsAt100EntitiesOr3MiB()
    {
        Assert.Equal("audit20261208", AuditTableFormat.TableName("audit", new DateOnly(2026, 12, 8)));

        var older = AuditTableFormat.BuildRowKey(Now.AddMinutes(-5), Guid.CreateVersion7(Now.AddMinutes(-5)));
        var newer = AuditTableFormat.BuildRowKey(Now, Guid.CreateVersion7(Now));
        Assert.True(string.CompareOrdinal(newer, older) < 0);

        var countEntities = Enumerable.Range(0, 205)
            .Select(i => new TableEntity(ShopA.ToString("N"), $"rk-{i:D4}") { ["Event"] = "{\"v\":1}" })
            .ToArray();
        var countBatches = AuditTableFormat.PartitionBatches(countEntities);
        Assert.Equal([100, 100, 5], countBatches.Select(b => b.Count).ToArray());

        // Large payload entities force a size split well before 100 entities.
        var bigPayload = new string('a', 15_000);
        var sizeEntities = Enumerable.Range(0, 10)
            .Select(i => new TableEntity(ShopA.ToString("N"), $"rk-{i:D4}") { ["Event"] = bigPayload })
            .ToArray();
        var sizeBatches = AuditTableFormat.PartitionBatches(sizeEntities, maxCount: 100, maxBytes: 40_000);
        Assert.True(sizeBatches.Count > 1);
        Assert.Equal(10, sizeBatches.Sum(b => b.Count));
    }

    [Fact]
    public async Task TableIndex_FallsBackPerEntityOn409AndRetriesTransientErrors()
    {
        var serviceClient = Substitute.For<TableServiceClient>();
        var tableClient = Substitute.For<TableClient>();
        serviceClient.GetTableClient("audit20261208").Returns(tableClient);

        var submitCalls = 0;
        tableClient.SubmitTransactionAsync(
                Arg.Any<IEnumerable<TableTransactionAction>>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<Response<IReadOnlyList<Response>>>>(_ =>
            {
                submitCalls++;
                if (submitCalls == 1)
                {
                    throw new RequestFailedException(503, "Transient unavailable");
                }

                throw new RequestFailedException(409, "EntityAlreadyExists");
            });

        var addCalls = 0;
        tableClient.AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                addCalls++;
                if (addCalls == 1)
                {
                    throw new RequestFailedException(409, "EntityAlreadyExists");
                }

                return Task.FromResult(Substitute.For<Response>());
            });

        var sut = new AuditTableIndex(
            serviceClient,
            "audit",
            createIfNotExists: false,
            TimeProvider.System,
            retryDelays: [TimeSpan.Zero, TimeSpan.Zero]);

        var events = new[]
        {
            CreateOutboxItem(1, ShopA, Now),
            CreateOutboxItem(2, ShopA, Now.AddSeconds(1)),
        };

        await sut.IndexBatchAsync(ShopA, new DateOnly(2026, 12, 8), events, CancellationToken.None);

        Assert.Equal(2, submitCalls);
        Assert.Equal(2, addCalls);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void OptionsValidator_RefusesLocalOnlySettingsOutsideDevAndTesting(string environmentName)
    {
        var validator = new AuditOptionsValidator(new FakeHostEnvironment(environmentName));

        var disabled = new AuditOptions { Provider = AuditOptions.DisabledProvider };
        Assert.True(validator.Validate(null, disabled).Failed);

        var connString = new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            ConnectionString = "UseDevelopmentStorage=true",
        };
        Assert.True(validator.Validate(null, connString).Failed);

        var autoCreate = new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            BlobServiceUri = "https://audit.blob.core.windows.net",
            TableServiceUri = "https://audit.table.core.windows.net",
            CreateIfNotExists = true,
        };
        Assert.True(validator.Validate(null, autoCreate).Failed);

        var validProd = new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            BlobServiceUri = "https://audit.blob.core.windows.net",
            TableServiceUri = "https://audit.table.core.windows.net",
        };
        Assert.True(validator.Validate(null, validProd).Succeeded);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void OptionsValidator_AllowsDisabledAndAzuriteInDevAndTesting(string environmentName)
    {
        var validator = new AuditOptionsValidator(new FakeHostEnvironment(environmentName));

        Assert.True(validator.Validate(null, new AuditOptions { Provider = AuditOptions.DisabledProvider }).Succeeded);

        var azurite = new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            ConnectionString = "UseDevelopmentStorage=true",
            CreateIfNotExists = true,
        };
        Assert.True(validator.Validate(null, azurite).Succeeded);

        var unconfiguredAzure = new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
        };
        Assert.True(validator.Validate(null, unconfiguredAzure).Failed);

        var badWindow = new AuditOptions
        {
            Provider = AuditOptions.DisabledProvider,
            SearchWindowDays = 8,
        };
        Assert.True(validator.Validate(null, badWindow).Failed);
    }

    [Fact]
    public void AppSettingsDefaults_ValidateInDevelopmentAndFailClosedInProduction()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .Build();

        var options = configuration
            .GetSection(AuditOptions.SectionName)
            .Get<AuditOptions>();

        Assert.NotNull(options);
        Assert.Equal(AuditOptions.DisabledProvider, options.Provider);

        var devValidator = new AuditOptionsValidator(new FakeHostEnvironment("Development"));
        Assert.True(devValidator.Validate(null, options).Succeeded);

        var prodValidator = new AuditOptionsValidator(new FakeHostEnvironment("Production"));
        Assert.True(prodValidator.Validate(null, options).Failed);
    }

    [Fact]
    public async Task Shipper_RetainsRowsWhenBlobFailsAndDeletesRowsWhenTableFails()
    {
        using var meter = new Meter("Test.Audit.Shipper.Failures");
        var metrics = new AuditMetrics(meter);
        var outbox = new FakeAuditOutboxStore();
        var archive = Substitute.For<IAuditArchive>();
        var tableIndex = Substitute.For<IAuditSearchIndex>();
        var options = Microsoft.Extensions.Options.Options.Create(new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            BlobServiceUri = "https://audit.blob.core.windows.net",
            TableServiceUri = "https://audit.table.core.windows.net",
        });

        outbox.Pages[Guid.Empty] = [new PendingAuditShop(ShopA, Now.AddMinutes(-5)), new PendingAuditShop(ShopB, Now.AddMinutes(-2))];
        outbox.Batches[ShopA] = [CreateOutboxItem(10, ShopA, Now.AddMinutes(-5))];
        outbox.Batches[ShopB] = [CreateOutboxItem(20, ShopB, Now.AddMinutes(-2))];

        archive.AppendAsync(ShopA, Arg.Any<DateOnly>(), Arg.Any<IReadOnlyList<AuditOutboxItem>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("Blob unreachable")));
        tableIndex.IndexBatchAsync(ShopB, Arg.Any<DateOnly>(), Arg.Any<IReadOnlyList<AuditOutboxItem>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("TableNotFound")));

        long tableSkipped = 0;
        long blobFailures = 0;
        long tableFailures = 0;
        using var listener = CreateMetricListener(meter, (name, value, tags) =>
        {
            if (name == AuditMetrics.TableSkippedInstrument)
            {
                tableSkipped += value;
            }
            else if (name == AuditMetrics.ShipFailuresInstrument)
            {
                foreach (var tag in tags)
                {
                    if (tag.Key == "stage")
                    {
                        if (tag.Value?.ToString() == "blob")
                        {
                            blobFailures += value;
                        }

                        if (tag.Value?.ToString() == "table")
                        {
                            tableFailures += value;
                        }
                    }
                }
            }
        });

        var sut = new AuditShipper(outbox, archive, tableIndex, options, metrics, NullLogger<AuditShipper>.Instance);
        var shipped = await sut.ShipPendingAsync(Now, CancellationToken.None);

        Assert.Equal(1, shipped);
        Assert.DoesNotContain(outbox.Deleted, entry => entry.ShopId == ShopA);
        var deletedB = Assert.Single(outbox.Deleted, entry => entry.ShopId == ShopB);
        Assert.Equal([20L], deletedB.Ids);
        Assert.Equal(1, blobFailures);
        Assert.Equal(1, tableFailures);
        Assert.Equal(1, tableSkipped);
    }

    [Fact]
    public async Task Shipper_ComputesGlobalLagAcrossPagesLogsWarningAndResetsToZeroWhenIdle()
    {
        using var meter = new Meter("Test.Audit.Shipper.Lag");
        var metrics = new AuditMetrics(meter);
        var outbox = new FakeAuditOutboxStore();
        var archive = Substitute.For<IAuditArchive>();
        var tableIndex = Substitute.For<IAuditSearchIndex>();
        var logger = new RecordingLogger<AuditShipper>();
        var options = Microsoft.Extensions.Options.Options.Create(new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            ShipIntervalMinutes = 15,
            LagAlertMultiplier = 2,
            BlobServiceUri = "https://audit.blob.core.windows.net",
            TableServiceUri = "https://audit.table.core.windows.net",
        });

        // Page 1 has 100 shops (oldest = Now - 10m); Page 2 has 1 shop (oldest = Now - 45m -> exceeds 30m threshold).
        var page1 = Enumerable.Range(1, AuditOutboxRepository.ShopPageSize)
            .Select(i => new PendingAuditShop(
                Guid.Parse($"00000000-0000-0000-0000-{i:D12}"),
                Now.AddMinutes(-10)))
            .ToList();
        var lastPage1Shop = page1[^1].ShopId;
        var page2 = new List<PendingAuditShop>
        {
            new(Guid.Parse("00000000-0000-0000-0001-000000000001"), Now.AddMinutes(-45)),
        };

        outbox.Pages[Guid.Empty] = page1;
        outbox.Pages[lastPage1Shop] = page2;

        var sut = new AuditShipper(outbox, archive, tableIndex, options, metrics, logger);
        await sut.ShipPendingAsync(Now, CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(45).TotalSeconds, metrics.CurrentOutboxLagSeconds);
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning
                && entry.Message.Contains("lag", StringComparison.OrdinalIgnoreCase));

        // Idle tick resets lag gauge to 0.
        outbox.Pages.Clear();
        await sut.ShipPendingAsync(Now.AddMinutes(15), CancellationToken.None);
        Assert.Equal(0.0, metrics.CurrentOutboxLagSeconds);
    }

    [Fact]
    public async Task Shipper_GroupsEventsByUtcDayAcrossMidnight()
    {
        using var meter = new Meter("Test.Audit.Shipper.Midnight");
        var metrics = new AuditMetrics(meter);
        var outbox = new FakeAuditOutboxStore();
        var archive = Substitute.For<IAuditArchive>();
        var tableIndex = Substitute.For<IAuditSearchIndex>();
        var options = Microsoft.Extensions.Options.Options.Create(new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            BlobServiceUri = "https://audit.blob.core.windows.net",
            TableServiceUri = "https://audit.table.core.windows.net",
        });

        var day1 = new DateTimeOffset(2026, 12, 7, 23, 59, 50, TimeSpan.Zero);
        var day2 = new DateTimeOffset(2026, 12, 8, 0, 0, 10, TimeSpan.Zero);
        var batch = new[] { CreateOutboxItem(1, ShopA, day1), CreateOutboxItem(2, ShopA, day2) };

        outbox.Pages[Guid.Empty] = [new PendingAuditShop(ShopA, day1)];
        outbox.Batches[ShopA] = batch;

        var sut = new AuditShipper(outbox, archive, tableIndex, options, metrics, NullLogger<AuditShipper>.Instance);
        var shipped = await sut.ShipPendingAsync(day2.AddMinutes(5), CancellationToken.None);

        Assert.Equal(2, shipped);
        await archive.Received(1).AppendAsync(
            ShopA,
            new DateOnly(2026, 12, 7),
            Arg.Is<IReadOnlyList<AuditOutboxItem>>(l => l.Count == 1),
            Arg.Any<CancellationToken>());
        await archive.Received(1).AppendAsync(
            ShopA,
            new DateOnly(2026, 12, 8),
            Arg.Is<IReadOnlyList<AuditOutboxItem>>(l => l.Count == 1),
            Arg.Any<CancellationToken>());
        await tableIndex.Received(1).IndexBatchAsync(
            ShopA,
            new DateOnly(2026, 12, 7),
            Arg.Is<IReadOnlyList<AuditOutboxItem>>(l => l.Count == 1),
            Arg.Any<CancellationToken>());
        await tableIndex.Received(1).IndexBatchAsync(
            ShopA,
            new DateOnly(2026, 12, 8),
            Arg.Is<IReadOnlyList<AuditOutboxItem>>(l => l.Count == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CaptureInterceptor_StagesOnSaveDetachesAfterSaveAndClearsOnClearChanges()
    {
        var buffer = new AuditStagingBuffer();
        var auditContext = Substitute.For<IAuditContext>();
        auditContext.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(new AuditActor(AuditActorKind.User, ShopB, "Owner", null));
        var interceptor = new AuditCaptureInterceptor(auditContext, buffer, new AuditEventWriter(), TimeProvider.System);

        var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-interceptor-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        await using var context = new ApplicationDbContext(dbOptions, auditStagingBuffer: buffer);
        var unitOfWork = new UnitOfWork(context, buffer);

        buffer.Stage(new StagedAuditEvent(
            ShopA,
            AuditActions.ExportJobRequested,
            AuditCategory.Fact,
            new AuditEntityRef("ExportJob", "j1")));
        unitOfWork.ClearChanges();
        Assert.False(buffer.HasEvents);

        buffer.Stage(new StagedAuditEvent(
            ShopA,
            AuditActions.ExportJobRequested,
            AuditCategory.Fact,
            new AuditEntityRef("ExportJob", "j2")));
        await unitOfWork.SaveChangesAsync();

        Assert.False(buffer.HasEvents);
        Assert.Empty(context.ChangeTracker.Entries<AuditOutboxEntry>());
        var stored = await context.AuditOutboxEntries.AsNoTracking().ToListAsync();
        Assert.Single(stored);
        Assert.Equal(ShopA, stored[0].ShopId);
        Assert.Contains("ExportJob.Requested", stored[0].Payload, StringComparison.Ordinal);
    }

    private static AuditOutboxItem CreateOutboxItem(long id, Guid shopId, DateTimeOffset occurredAt)
    {
        var eventId = Guid.CreateVersion7(occurredAt);
        var payload = $$"""{"v":1,"id":"{{eventId:D}}","shopId":"{{shopId:D}}","action":"ExportJob.Requested","category":"Fact"}""";
        return new AuditOutboxItem(id, eventId, shopId, occurredAt, payload);
    }

    private static MeterListener CreateMetricListener(
        Meter targetMeter,
        Action<string, long, ReadOnlySpan<KeyValuePair<string, object?>>> onLongMeasurement)
    {
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, targetMeter))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            onLongMeasurement(instrument.Name, measurement, tags));
        listener.Start();
        return listener;
    }

    private sealed class FakeAuditOutboxStore : IAuditOutboxStore
    {
        public Dictionary<Guid, IReadOnlyList<PendingAuditShop>> Pages { get; } = [];
        public Dictionary<Guid, IReadOnlyList<AuditOutboxItem>> Batches { get; } = [];
        public List<(Guid ShopId, long[] Ids)> Deleted { get; } = [];

        public Task<IReadOnlyList<PendingAuditShop>> ReadPendingShopPageAsync(
            Guid afterShopId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingAuditShop>>(
                Pages.TryGetValue(afterShopId, out var page) ? page : []);

        public Task<IReadOnlyList<AuditOutboxItem>> ReadBatchAsync(
            Guid shopId,
            int maxBatchEvents,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AuditOutboxItem>>(
                Batches.TryGetValue(shopId, out var batch) ? batch : []);

        public Task DeleteShippedAsync(
            Guid shopId,
            IReadOnlyCollection<long> ids,
            CancellationToken cancellationToken)
        {
            Deleted.Add((shopId, [.. ids]));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Intelibill.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
