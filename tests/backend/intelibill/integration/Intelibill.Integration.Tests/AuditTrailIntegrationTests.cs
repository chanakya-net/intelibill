using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using DotNet.Testcontainers.Builders;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Interfaces;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Audit;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class AuditTrailIntegrationTests(PostgreSqlTestFixture fixture)
{
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.34.0";
    private const string AzuriteAccountKey =
        "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

    [Fact]
    public async Task Outbox_EnforcesRlsGrantsAndPendingShopsLookupUnderRestrictedRole()
    {
        await using var db = await fixture.AcquireDatabaseAsync();
        var shopA = Guid.NewGuid();
        var shopB = Guid.NewGuid();
        var eventIdA = Guid.CreateVersion7();
        var occurredA = DateTimeOffset.UtcNow.AddMinutes(-5);
        var payloadA = $$"""{"v":1,"id":"{{eventIdA:D}}","shopId":"{{shopA:D}}","action":"ExportJob.Requested"}""";

        await using var runtimeConn = new NpgsqlConnection(db.RuntimeConnectionString);
        await runtimeConn.OpenAsync();

        // 1. Insert under shopA succeeds; inserting for shopB under shopA fails RLS (42501).
        await using (var tx = await runtimeConn.BeginTransactionAsync())
        {
            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "SELECT set_config('app.active_shop_id', @shop, true);",
                ("shop", shopA.ToString("D")));

            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "INSERT INTO public.audit_outbox (event_id, shop_id, occurred_at, payload) VALUES (@eid, @shop, @at, @payload);",
                ("eid", eventIdA),
                ("shop", shopA),
                ("at", occurredA),
                ("payload", payloadA));

            await tx.CommitAsync();
        }

        await using (var tx = await runtimeConn.BeginTransactionAsync())
        {
            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "SELECT set_config('app.active_shop_id', @shop, true);",
                ("shop", shopA.ToString("D")));

            var crossShopInsert = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteNonQueryAsync(
                    runtimeConn,
                    tx,
                    "INSERT INTO public.audit_outbox (event_id, shop_id, occurred_at, payload) VALUES (@eid, @shop, @at, @payload);",
                    ("eid", Guid.CreateVersion7()),
                    ("shop", shopB),
                    ("at", occurredA),
                    ("payload", payloadA)));
            Assert.Equal("42501", crossShopInsert.SqlState);
            await tx.RollbackAsync();
        }

        // 2. Under shopB, shopA's row is invisible.
        await using (var tx = await runtimeConn.BeginTransactionAsync())
        {
            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "SELECT set_config('app.active_shop_id', @shop, true);",
                ("shop", shopB.ToString("D")));

            var visibleToB = await ExecuteScalarLongAsync(
                runtimeConn,
                tx,
                "SELECT count(*) FROM public.audit_outbox;");
            Assert.Equal(0L, visibleToB);
            await tx.CommitAsync();
        }

        // 3. UPDATE and TRUNCATE are refused for the runtime role; DELETE succeeds.
        await using (var tx = await runtimeConn.BeginTransactionAsync())
        {
            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "SELECT set_config('app.active_shop_id', @shop, true);",
                ("shop", shopA.ToString("D")));

            var updateEx = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteNonQueryAsync(
                    runtimeConn,
                    tx,
                    "UPDATE public.audit_outbox SET payload = '{}' WHERE shop_id = @shop;",
                    ("shop", shopA)));
            Assert.Equal("42501", updateEx.SqlState);
            await tx.RollbackAsync();
        }

        var truncateEx = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteNonQueryAsync(runtimeConn, null, "TRUNCATE public.audit_outbox;"));
        Assert.Equal("42501", truncateEx.SqlState);

        // 4. Lookup returns shopA with no session context, and returns empty when shop or user context is set.
        var pending = await ReadPendingShopsAsync(runtimeConn, null, Guid.Empty);
        var pendingShop = Assert.Single(pending);
        Assert.Equal(shopA, pendingShop.ShopId);

        await using (var tx = await runtimeConn.BeginTransactionAsync())
        {
            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "SELECT set_config('app.active_shop_id', @shop, true);",
                ("shop", shopA.ToString("D")));
            Assert.Empty(await ReadPendingShopsAsync(runtimeConn, tx, Guid.Empty));
            await tx.RollbackAsync();
        }

        await using (var tx = await runtimeConn.BeginTransactionAsync())
        {
            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "SELECT set_config('app.current_user_id', @user, true);",
                ("user", Guid.NewGuid().ToString("D")));
            Assert.Empty(await ReadPendingShopsAsync(runtimeConn, tx, Guid.Empty));
            await tx.RollbackAsync();
        }

        // 5. Grant check passes when audit_outbox lacks UPDATE and fails if UPDATE is granted.
        await using var ownerConn = new NpgsqlConnection(db.MigratorConnectionString);
        await ownerConn.OpenAsync();
        Assert.Empty(await RunGrantCheckQueryAsync(ownerConn, RestrictedRuntimeRole.Name));

        await ExecuteNonQueryAsync(
            ownerConn,
            null,
            $"GRANT UPDATE ON public.audit_outbox TO {RestrictedRuntimeRole.Name};");
        Assert.Contains("audit_outbox", await RunGrantCheckQueryAsync(ownerConn, RestrictedRuntimeRole.Name));

        await ExecuteNonQueryAsync(
            ownerConn,
            null,
            $"REVOKE UPDATE ON public.audit_outbox FROM {RestrictedRuntimeRole.Name};");

        // 6. DELETE succeeds under shopA.
        await using (var tx = await runtimeConn.BeginTransactionAsync())
        {
            await ExecuteNonQueryAsync(
                runtimeConn,
                tx,
                "SELECT set_config('app.active_shop_id', @shop, true);",
                ("shop", shopA.ToString("D")));
            await ExecuteNonQueryAsync(runtimeConn, tx, "DELETE FROM public.audit_outbox WHERE shop_id = @shop;", ("shop", shopA));
            await tx.CommitAsync();
        }
    }

    [Fact]
    public async Task StagedAuditRows_CommitWithBusinessWriteAndRollBackWithTransaction()
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-tx");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Request export job -> stages and commits ExportJob.Requested.
        using var enqueue = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "audit-op-1",
                kind = "Sales",
                parameters = new { format = "xlsx", level = "summary" },
            });
        Assert.Equal(HttpStatusCode.Accepted, enqueue.StatusCode);

        // Synchronous sales export download -> AuditedReadFilter records SyncExport.Downloaded.
        using var download = await client.GetAsync("/api/exports/sales?format=xlsx&level=summary");
        download.EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.AuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.ShopId == shopId)
            .OrderBy(e => e.Id)
            .ToListAsync();

        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.ExportJobRequested, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.SyncExportDownloaded, StringComparison.Ordinal));

        // Explicit rollback discards staged audit rows.
        var countBefore = rows.Count;
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantWriteScope>();
        var recorder = scope.ServiceProvider.GetRequiredService<IAuditRecorder>();

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopId, CancellationToken.None);
        recorder.Stage(new StagedAuditEvent(
            shopId,
            AuditActions.ExportJobRequested,
            AuditCategory.Fact,
            new AuditEntityRef("ExportJob", Guid.NewGuid().ToString("D"))));
        await uow.SaveChangesAsync();
        await uow.RollbackTransactionAsync();

        var countAfter = await db.AuditOutboxEntries.AsNoTracking().CountAsync(e => e.ShopId == shopId);
        Assert.Equal(countBefore, countAfter);
    }

    [Fact]
    public async Task AuditedDownload_FailsClosedWith503WhenOutboxWriterThrows()
    {
        await using var factory = new ApiWebApplicationFactory(
            fixture,
            configureTestServices: services =>
            {
                services.RemoveAll<IAuditOutboxWriter>();
                services.AddScoped<IAuditOutboxWriter, FailingAuditOutboxWriter>();
            });
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (_, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-503");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync("/api/exports/sales?format=xlsx&level=summary");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(Errors.Audit.RecordingUnavailable.Code, body, StringComparison.Ordinal);
        Assert.DoesNotContain("simulated-outbox-failure", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shipper_EndToEndWithPostgresAndAzuriteShipsDeduplicatesAndDrains()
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

        await using var factory = new ApiWebApplicationFactory(fixture, runtimeIdentityOutsideRequests: true);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-ship");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var enqueue = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "ship-op-1",
                kind = "Sales",
                parameters = new { format = "xlsx", level = "summary" },
            });
        Assert.Equal(HttpStatusCode.Accepted, enqueue.StatusCode);

        var auditOptions = Microsoft.Extensions.Options.Options.Create(new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            ConnectionString = connectionString,
            CreateIfNotExists = true,
            ContainerName = "audit",
            TableNamePrefix = "audit",
        });

        using var meter = new Meter("Integration.Audit.Shipper");
        var metrics = new AuditMetrics(meter);
        using var blobArchive = new AuditBlobArchive(auditOptions);
        var tableIndex = new AuditTableIndex(auditOptions, TimeProvider.System);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantWriteScope>();
        var repository = new AuditOutboxRepository(db);
        var store = new PostgresAuditOutboxStore(db, tenantScope, repository);
        var shipper = new AuditShipper(store, blobArchive, tableIndex, auditOptions, metrics, NullLogger<AuditShipper>.Instance);

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        // Simulate a crash before delete by appending & indexing once, then running the full shipper.
        var initialBatch = await store.ReadBatchAsync(shopId, 50, CancellationToken.None);
        Assert.NotEmpty(initialBatch);
        await blobArchive.AppendAsync(shopId, today, initialBatch, CancellationToken.None);
        await tableIndex.EnsureRecentTablesAsync(today, CancellationToken.None);
        await tableIndex.IndexBatchAsync(shopId, today, initialBatch, CancellationToken.None);

        var shipped = await shipper.ShipPendingAsync(now, CancellationToken.None);
        Assert.Equal(initialBatch.Count, shipped);

        // Outbox is drained.
        Assert.Empty(await store.ReadPendingShopPageAsync(Guid.Empty, CancellationToken.None));

        // Blob has duplicated lines from the crash-before-delete; AuditEventDeduplicator collapses them cleanly.
        var blobClient = new BlobServiceClient(connectionString)
            .GetBlobContainerClient("audit")
            .GetBlobClient(AuditBlobFormat.BlobPath(shopId, today));
        var blobDownload = await blobClient.DownloadStreamingAsync();
        await using var blobStream = blobDownload.Value.Content;
        var rawLines = AuditBlobFormat.DecompressGzipMembers(blobStream);
        Assert.Equal(initialBatch.Count * 2, rawLines.Count);

        var deduped = new AuditEventDeduplicator().DeduplicateLines(rawLines);
        Assert.Equal(initialBatch.Count, deduped.Count);

        // Table has exact deduplicated entities (409 fallback was idempotent).
        var tableClient = new TableServiceClient(connectionString)
            .GetTableClient(AuditTableFormat.TableName("audit", today));
        var tableEntities = new List<TableEntity>();
        await foreach (var entity in tableClient.QueryAsync<TableEntity>($"PartitionKey eq '{shopId:N}'"))
        {
            tableEntities.Add(entity);
        }

        Assert.Equal(initialBatch.Count, tableEntities.Count);
    }

    private static async Task ExecuteNonQueryAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? tx,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var cmd = new NpgsqlCommand(sql, connection, tx);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> ExecuteScalarLongAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? tx,
        string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, connection, tx);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<List<PendingAuditShop>> ReadPendingShopsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? tx,
        Guid after)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT shop_id, oldest_occurred_at FROM public.audit_outbox_pending_shops(@after);",
            connection,
            tx);
        cmd.Parameters.AddWithValue("after", after);

        var list = new List<PendingAuditShop>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new PendingAuditShop(reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1)));
        }

        return list;
    }

    private static async Task<List<string>> RunGrantCheckQueryAsync(NpgsqlConnection connection, string roleName)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT c.relname AS table_name
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public'
              AND c.relkind = 'r'
              AND c.relname <> '__EFMigrationsHistory'
              AND NOT (has_table_privilege(@role, c.oid, 'SELECT')
                   AND has_table_privilege(@role, c.oid, 'INSERT')
                   AND (CASE WHEN c.relname IN ('audit_outbox', 'identity_audit_outbox')
                             THEN NOT has_table_privilege(@role, c.oid, 'UPDATE')
                             ELSE has_table_privilege(@role, c.oid, 'UPDATE')
                        END)
                   AND has_table_privilege(@role, c.oid, 'DELETE'))
            ORDER BY c.relname;
            """,
            connection);
        cmd.Parameters.AddWithValue("role", roleName);

        var rows = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private sealed class FailingAuditOutboxWriter : IAuditOutboxWriter
    {
        public Task WriteAsync(SerializedAuditEvent auditEvent, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("simulated-outbox-failure");
    }
}
