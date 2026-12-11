using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Audit;
using Intelibill.Infrastructure.Services.Exports.Streaming;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class AuditReadIntegrationTests(PostgreSqlTestFixture fixture)
{
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.34.0";
    private const string AzuriteAccountKey =
        "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task OwnerAuditEventsEndpoint_ReturnsPendingEventsRecordsViewedAndRefusesWindowExceeded()
#pragma warning restore CA1506
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-read");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Trigger a couple of audited events (ExportJob.Requested + SyncExport.Downloaded).
        using var enqueue = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "audit-read-op-1",
                kind = "Sales",
                parameters = new { format = "xlsx", level = "summary" },
            });
        Assert.Equal(HttpStatusCode.Accepted, enqueue.StatusCode);

        using var download = await client.GetAsync("/api/exports/sales?format=xlsx&level=summary");
        download.EnsureSuccessStatusCode();

        // Owner queries GET /api/audit/events.
        using var listResponse = await client.GetAsync("/api/audit/events?limit=10");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listJson = await listResponse.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(listJson);
        Assert.Equal(7, doc.RootElement.GetProperty("searchWindowDays").GetInt32());
        var items = doc.RootElement.GetProperty("items");
        Assert.True(items.GetArrayLength() >= 2);

        // Requesting older than 7 days returns 400 with Audit.WindowExceeded.
        var oldFrom = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-10).ToString("O", CultureInfo.InvariantCulture));
        using var exceeded = await client.GetAsync($"/api/audit/events?from={oldFrom}");
        Assert.Equal(HttpStatusCode.BadRequest, exceeded.StatusCode);
        var exceededBody = await exceeded.Content.ReadAsStringAsync();
        Assert.Contains(Errors.Audit.WindowExceeded.Code, exceededBody, StringComparison.Ordinal);

        // AuditLog.Viewed was recorded in audit_outbox (throttled to 1 within the hour).
        using var secondList = await client.GetAsync("/api/audit/events?limit=10");
        Assert.Equal(HttpStatusCode.OK, secondList.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var viewedCount = await db.AuditOutboxEntries
            .AsNoTracking()
            .CountAsync(e => e.ShopId == shopId && e.Payload.Contains(AuditActions.AuditLogViewed));
        Assert.Equal(1, viewedCount);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task OwnerAuditSearchExportJob_EnqueuesWithKind9AndProducesZipFromAzuriteArchive()
#pragma warning restore CA1506
    {
        await using var azurite = new ContainerBuilder(AzuriteImage)
            .WithCommand("azurite", "--blobHost", "0.0.0.0", "--tableHost", "0.0.0.0", "--skipApiVersionCheck")
            .WithPortBinding(10000, true)
            .WithPortBinding(10002, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(10000).UntilInternalTcpPortIsAvailable(10002))
            .Build();
        await azurite.StartAsync();

        var blobPort = azurite.GetMappedPublicPort(10000);
        var tablePort = azurite.GetMappedPublicPort(10002);
        var connectionString = string.Create(
            CultureInfo.InvariantCulture,
            $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey={AzuriteAccountKey};" +
            $"BlobEndpoint=http://{azurite.Hostname}:{blobPort}/devstoreaccount1;" +
            $"TableEndpoint=http://{azurite.Hostname}:{tablePort}/devstoreaccount1;");

        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-search-job");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        // Enqueue an AuditSearch job -> proves ck_export_jobs_kind allows kind = 9 in PostgreSQL!
        using var enqueue = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "audit-search-op-1",
                kind = "AuditSearch",
                parameters = new
                {
                    from = now.AddDays(-1).ToString("O", CultureInfo.InvariantCulture),
                    to = now.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture),
                },
            });
        Assert.Equal(HttpStatusCode.Accepted, enqueue.StatusCode);

        // Append events to Azurite blob archive, rebuild table, and run AuditSearchExportStreamingProducer.
        var auditOptions = Microsoft.Extensions.Options.Options.Create(new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            ConnectionString = connectionString,
            CreateIfNotExists = true,
            ContainerName = "audit",
            TableNamePrefix = "audit",
        });

        using var archive = new AuditBlobArchive(auditOptions);
        var blobReader = new AuditBlobReader(auditOptions);
        var tableIndex = new AuditTableIndex(auditOptions, TimeProvider.System);
        var tableQuery = new AuditTableQueryService(auditOptions);
        var rebuilder = new AuditTableRebuilder(blobReader, tableIndex, NullLogger<AuditTableRebuilder>.Instance);

        var eventId = Guid.CreateVersion7(now);
        var payload =
            $"{{\"v\":1,\"id\":\"{eventId:D}\",\"shopId\":\"{shopId:D}\",\"occurredAt\":\"{now:O}\"," +
            $"\"actor\":{{\"kind\":\"User\",\"userId\":null,\"role\":\"Owner\",\"deviceId\":null}}," +
            $"\"action\":\"Sale.Cancelled\",\"category\":\"Fact\",\"entity\":{{\"type\":\"Sale\"," +
            $"\"id\":\"sale-99\"}},\"traceId\":null}}";
        var item = new AuditOutboxItem(1, eventId, shopId, now, payload);

        await archive.AppendAsync(shopId, today, [item], CancellationToken.None);
        await archive.AppendAsync(shopId, today, [item], CancellationToken.None); // duplicate member

        var rebuildResult = await rebuilder.RebuildAsync(shopId, today, today, CancellationToken.None);
        Assert.Equal(1, rebuildResult.EventsIndexed);
        Assert.Equal(1, rebuildResult.DuplicateEventsSkipped);

        await VerifyTableAndExportAsync(shopId, now, today, blobReader, tableQuery);
    }

    private static async Task VerifyTableAndExportAsync(
        Guid shopId,
        DateTimeOffset now,
        DateOnly today,
        AuditBlobReader blobReader,
        AuditTableQueryService tableQuery)
    {
        var tablePage = await tableQuery.QueryDayAsync(
            shopId,
            today,
            new AuditEventFilter(now.AddMinutes(-5), now.AddMinutes(5)),
            afterRowKey: null,
            limit: 10,
            CancellationToken.None);
        Assert.Single(tablePage.Rows);

        var storageOptions = Microsoft.Extensions.Options.Options.Create(new FileStorageOptions());
        var producer = new AuditSearchExportStreamingProducer(blobReader, storageOptions);
        using var zipOut = new MemoryStream();
        var produced = await producer.ProduceAsync(
            new ExportJobExecutionContext(
                Guid.NewGuid(),
                shopId,
                Guid.NewGuid(),
                ExportJobKind.AuditSearch,
                $$"""{"from":"{{today:yyyy-MM-dd}}","to":"{{today:yyyy-MM-dd}}"}""",
                now),
            zipOut,
            CancellationToken.None);

        Assert.False(produced.IsError);
        zipOut.Position = 0;
        using var zip = new ZipArchive(zipOut, ZipArchiveMode.Read);
        using var ndjsonReader = new StreamReader(zip.GetEntry("audit-events.ndjson")!.Open(), Encoding.UTF8);
        var ndjson = await ndjsonReader.ReadToEndAsync();
        Assert.Single(ndjson.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("sale-99", ndjson, StringComparison.Ordinal);
    }
}
