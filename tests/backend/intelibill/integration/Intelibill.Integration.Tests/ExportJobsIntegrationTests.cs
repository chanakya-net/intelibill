using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class ExportJobsIntegrationTests(PostgreSqlTestFixture fixture)
{
    [Fact]
    public async Task ExportJobs_EndToEndLifecycleRlsHeadersStaffForbiddenAndRetention()
    {
        var notifications = new RecordingShopUpdatesNotifier();
        var stubProducer = new StubGstr1Producer();

        await using var factory = new ApiWebApplicationFactory(
            fixture,
            configureTestServices: services =>
            {
                services.RemoveAll<IExportStreamingProducer>();
                services.AddSingleton<IExportStreamingProducer>(stubProducer);
                services.RemoveAll<IShopUpdatesNotifier>();
                services.AddSingleton<IShopUpdatesNotifier>(notifications);
            });
        await factory.InitializeAsync();

        using var ownerClient = CreateClient(factory);
        var (shopA, tokenA) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(ownerClient, "exports-a");
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var shopBClient = CreateClient(factory);
        var (shopB, tokenB) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(shopBClient, "exports-b");
        shopBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        // 1. Invalid parameters are refused synchronously with 400.
        using var invalidResponse = await ownerClient.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "invalid-params-op",
                kind = "Gstr1",
                parameters = new { returnType = "invalid", period = "2026-04" },
            });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        // 2. Staff users receive 403 Forbidden.
        var staffToken = await CreateStaffTokenAsync(ownerClient, tokenA, shopA);
        using var staffClient = CreateClient(factory);
        staffClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        using var staffList = await staffClient.GetAsync("/api/exports/jobs");
        Assert.Equal(HttpStatusCode.Forbidden, staffList.StatusCode);

        await VerifyExportJobLifecycleAsync(notifications, factory, ownerClient, shopA, shopBClient, shopB);
    }

    private static async Task VerifyExportJobLifecycleAsync(
        RecordingShopUpdatesNotifier notifications,
        ApiWebApplicationFactory factory,
        HttpClient ownerClient,
        Guid shopA,
        HttpClient shopBClient,
        Guid shopB)
    {
        // 3. Owner enqueues a valid job -> 202 Accepted + Location header.
        using var enqueueResponse = await ownerClient.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "gstr1-op-1",
                kind = "Gstr1",
                parameters = new { returnType = "gstr1", period = "2026-04", format = "json" },
            });
        Assert.Equal(HttpStatusCode.Accepted, enqueueResponse.StatusCode);
        var created = await enqueueResponse.Content.ReadFromJsonAsync<JsonElement>();
        var jobId = created.GetProperty("id").GetGuid();
        Assert.Equal("Queued", created.GetProperty("state").GetString());
        Assert.False(created.GetProperty("canDownload").GetBoolean());
        Assert.Equal($"/api/exports/jobs/{jobId:D}", enqueueResponse.Headers.Location?.ToString());

        // 4. Idempotent replay with reordered properties returns same job; different payload returns 409.
        using var replayResponse = await ownerClient.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "gstr1-op-1",
                kind = "Gstr1",
                parameters = new { format = "json", period = "2026-04", returnType = "gstr1" },
            });
        Assert.Equal(HttpStatusCode.Accepted, replayResponse.StatusCode);
        Assert.Equal(jobId, (await replayResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());

        using var conflictResponse = await ownerClient.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "gstr1-op-1",
                kind = "Gstr1",
                parameters = new { returnType = "gstr1", period = "2026-05", format = "json" },
            });
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);
        Assert.Contains("ExportJob.OperationKeyConflict", await conflictResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // 5. Downloading while Queued returns 409 ExportJob.NotReady.
        using var notReadyResponse = await ownerClient.GetAsync($"/api/exports/jobs/{jobId:D}/file");
        Assert.Equal(HttpStatusCode.Conflict, notReadyResponse.StatusCode);
        Assert.Contains("ExportJob.NotReady", await notReadyResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // 6. Cross-tenant RLS isolation: Shop B cannot see or download Shop A's job.
        using var foreignGet = await shopBClient.GetAsync($"/api/exports/jobs/{jobId:D}");
        Assert.Equal(HttpStatusCode.NotFound, foreignGet.StatusCode);
        using var foreignList = await shopBClient.GetAsync("/api/exports/jobs");
        foreignList.EnsureSuccessStatusCode();
        Assert.Equal(0, (await foreignList.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").GetArrayLength());

        await RunClaimedExportAsync(factory, shopA, jobId);

        await VerifyCompletedExportAsync(notifications, factory, ownerClient, shopA, shopB, jobId);
    }

    private static async Task RunClaimedExportAsync(ApiWebApplicationFactory factory, Guid shopA, Guid jobId)
    {
        // 7. Claim & execute via ExportJobClaimer + IExportJobRunner in fresh scopes.
        await using (var claimScope = factory.Services.CreateAsyncScope())
        {
            var claimer = claimScope.ServiceProvider.GetRequiredService<ExportJobClaimer>();
            Assert.True(await claimer.TryClaimSpecificAsync(shopA, jobId, CancellationToken.None));
        }

        await using (var runScope = factory.Services.CreateAsyncScope())
        {
            var runner = runScope.ServiceProvider.GetRequiredService<IExportJobRunner>();
            await runner.RunClaimedJobAsync(shopA, jobId, CancellationToken.None);
        }
    }

    private static async Task VerifyCompletedExportAsync(
        RecordingShopUpdatesNotifier notifications,
        ApiWebApplicationFactory factory,
        HttpClient ownerClient,
        Guid shopA,
        Guid shopB,
        Guid jobId)
    {
        Assert.Contains(
            notifications.Events,
            evt => evt.EventType == "ExportJobCompleted" && evt.ShopId == shopA && evt.ChangedIds.Contains(jobId));

        // 8. Completed job streams file with SHA-256 and GSTR figures hash headers.
        using var downloadResponse = await ownerClient.GetAsync($"/api/exports/jobs/{jobId:D}/file");
        Assert.Equal(HttpStatusCode.OK, downloadResponse.StatusCode);
        var downloadedBytes = await downloadResponse.Content.ReadAsByteArrayAsync();
        var expectedBytes = Encoding.UTF8.GetBytes(StubGstr1Producer.Payload);
        Assert.Equal(expectedBytes, downloadedBytes);
        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(expectedBytes)),
            downloadResponse.Headers.GetValues("X-Export-Sha256").Single());
        Assert.Equal(
            StubGstr1Producer.FiguresHash,
            downloadResponse.Headers.GetValues("X-Gst-Figures-Hash").Single());

        // 9. Second job verifies cursor pagination.
        using var secondEnqueue = await ownerClient.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "gstr1-op-2",
                kind = "Gstr1",
                parameters = new { returnType = "gstr1", period = "2026-04", format = "xlsx" },
            });
        Assert.Equal(HttpStatusCode.Accepted, secondEnqueue.StatusCode);
        var secondJobId = (await secondEnqueue.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var page1 = await ownerClient.GetAsync("/api/exports/jobs?limit=1");
        page1.EnsureSuccessStatusCode();
        var page1Json = await page1.Content.ReadFromJsonAsync<JsonElement>();
        var nextCursor = page1Json.GetProperty("nextCursor").GetString();
        Assert.NotNull(nextCursor);
        using var page2 = await ownerClient.GetAsync($"/api/exports/jobs?limit=1&cursor={Uri.EscapeDataString(nextCursor)}");
        page2.EnsureSuccessStatusCode();
        Assert.Equal(jobId, (await page2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items")[0].GetProperty("id").GetGuid());

        // Fallback sweep claim across shops picks up the second queued job.
        await using (var sweepScope = factory.Services.CreateAsyncScope())
        {
            var claimer = sweepScope.ServiceProvider.GetRequiredService<ExportJobClaimer>();
            var claimed = await claimer.ClaimNextAcrossShopsAsync(CancellationToken.None);
            Assert.Equal((shopA, secondJobId), claimed);
        }

        // 10. Retention sweep deletes blob and transitions completed job to Expired -> 404 ExportJob.Expired.
        await using (var retentionScope = factory.Services.CreateAsyncScope())
        {
            var retention = retentionScope.ServiceProvider.GetRequiredService<ExportJobRetentionService>();
            var purged = await retention.PurgeExpiredAsync(DateTimeOffset.UtcNow.AddDays(10), CancellationToken.None);
            Assert.Equal(1, purged);
        }

        using var expiredDownload = await ownerClient.GetAsync($"/api/exports/jobs/{jobId:D}/file");
        Assert.Equal(HttpStatusCode.NotFound, expiredDownload.StatusCode);
        Assert.Contains("ExportJob.Expired", await expiredDownload.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        await using (var storageScope = factory.Services.CreateAsyncScope())
        {
            var fileStore = storageScope.ServiceProvider.GetRequiredService<ITenantFileStore>();
            Assert.Null(await fileStore.OpenReadAsync(shopA, TenantFileKeys.ExportJob(shopA, jobId)));
        }

        // Suppress unused variable warning for shopB while confirming second shop was distinct.
        Assert.NotEqual(shopA, shopB);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ExportJobRunner_FailsWhenRequesterAuthorityWasRevokedBeforeExecution()
#pragma warning restore CA1506
    {
        var notifications = new RecordingShopUpdatesNotifier();
        var stubProducer = new StubGstr1Producer();

        await using var factory = new ApiWebApplicationFactory(
            fixture,
            configureTestServices: services =>
            {
                services.RemoveAll<IExportStreamingProducer>();
                services.AddSingleton<IExportStreamingProducer>(stubProducer);
                services.RemoveAll<IShopUpdatesNotifier>();
                services.AddSingleton<IShopUpdatesNotifier>(notifications);
            });
        await factory.InitializeAsync();

        using var client = CreateClient(factory);
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "exports-revoke");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var enqueueResponse = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = "revoke-op-1",
                kind = "Gstr1",
                parameters = new { returnType = "gstr1", period = "2026-04", format = "json" },
            });
        Assert.Equal(HttpStatusCode.Accepted, enqueueResponse.StatusCode);
        var jobId = (await enqueueResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        await using (var claimScope = factory.Services.CreateAsyncScope())
        {
            var claimer = claimScope.ServiceProvider.GetRequiredService<ExportJobClaimer>();
            Assert.True(await claimer.TryClaimSpecificAsync(shopId, jobId, CancellationToken.None));
        }

        // Demote requester to Staff before worker executes the job.
        await using (var demoteScope = factory.Services.CreateAsyncScope())
        {
            var db = demoteScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == shopId);
            membership.SetRole(ShopRole.Staff);
            await db.SaveChangesAsync();
        }

        await using (var runScope = factory.Services.CreateAsyncScope())
        {
            var runner = runScope.ServiceProvider.GetRequiredService<IExportJobRunner>();
            await runner.RunClaimedJobAsync(shopId, jobId, CancellationToken.None);
        }

        await using var inspectScope = factory.Services.CreateAsyncScope();
        var inspectDb = inspectScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var failed = await inspectDb.ExportJobs.AsNoTracking().SingleAsync(j => j.Id == jobId);
        Assert.Equal(ExportJobState.Failed, failed.State);
        Assert.Equal(Errors.ExportJob.RequesterNoLongerAuthorised.Code, failed.ErrorCode);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task WorkerSessionScope_EnforcesRlsAcrossRepeatableReadSnapshotsUnderRestrictedRole()
#pragma warning restore CA1506
    {
        await using var factory = new ApiWebApplicationFactory(
            fixture,
            runtimeIdentityOutsideRequests: true);
        await factory.InitializeAsync();

        using var clientA = CreateClient(factory);
        var (shopA, tokenA) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(clientA, "rls-worker-a");
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var clientB = CreateClient(factory);
        var (shopB, tokenB) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(clientB, "rls-worker-b");
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        var jobA = await EnqueueSalesJobAsync(clientA, "rls-a");
        var jobB = await EnqueueSalesJobAsync(clientB, "rls-b");

        // Resolve requester userId for shopA via direct migrator connection.
        Guid userA;
        await using (var conn = new NpgsqlConnection(factory.MigratorConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand("SELECT user_id FROM shop_memberships WHERE shop_id = @shop LIMIT 1", conn);
            cmd.Parameters.AddWithValue("shop", shopA);
            userA = (Guid)(await cmd.ExecuteScalarAsync())!;
        }

        // Fresh scope WITHOUT entering workerSessionScope sees ZERO export_jobs under restricted runtime role.
        await using (var emptyScope = factory.Services.CreateAsyncScope())
        {
            var db = emptyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(0, await db.ExportJobs.CountAsync());
        }

        // Fresh scope WITH workerSessionScope.Enter(userA, shopA) sets both app.active_shop_id and
        // app.current_user_id automatically across inner REPEATABLE READ READ ONLY snapshots and hides Shop B!
        await using (var workerScope = factory.Services.CreateAsyncScope())
        {
            var sessionScope = workerScope.ServiceProvider.GetRequiredService<IWorkerSessionScope>();
            sessionScope.Enter(userA, shopA);

            var db = workerScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");

            var activeShopSetting = await db.Database
                .SqlQueryRaw<string>("SELECT current_setting('app.active_shop_id', true) AS \"Value\"")
                .SingleAsync();
            var currentUserSetting = await db.Database
                .SqlQueryRaw<string>("SELECT current_setting('app.current_user_id', true) AS \"Value\"")
                .SingleAsync();

            Assert.Equal(shopA.ToString("D"), activeShopSetting);
            Assert.Equal(userA.ToString("D"), currentUserSetting);

            var visibleIds = await db.ExportJobs.AsNoTracking().Select(j => j.Id).ToListAsync();
            Assert.Equal([jobA], visibleIds);
            Assert.DoesNotContain(jobB, visibleIds);
        }
    }

    private static async Task<Guid> EnqueueSalesJobAsync(HttpClient client, string opKey)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = opKey,
                kind = "Sales",
                parameters = new { format = "xlsx", level = "summary" },
            });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<string> CreateStaffTokenAsync(HttpClient client, string ownerToken, Guid shopId)
    {
        var email = $"staff-{Guid.NewGuid():N}@intelibill.test";
        var password = "StaffPass1!";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { shopId },
            email,
            firstName = "Staff",
            lastName = "Tester",
            phoneNumber = $"+91{Random.Shared.NextInt64(6_000_000_000, 9_999_999_999)}",
            password,
            confirmPassword = password,
            role = "Staff",
        });

        using var createResponse = await client.SeedVerifiedStaffAsync(request);
        createResponse.EnsureSuccessStatusCode();

        using var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password });
        loginResponse.EnsureSuccessStatusCode();
        var body = await loginResponse.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static HttpClient CreateClient(ApiWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    private sealed class StubGstr1Producer : IExportStreamingProducer
    {
        public const string Payload = """{"gstin":"27ABCDE1234F1Z5","fp":"042026"}""";
        public const string FiguresHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        public ExportJobKind Kind => ExportJobKind.Gstr1;

        public async Task<ErrorOr<ExportJobProducedArtifact>> ProduceAsync(
            ExportJobExecutionContext context,
            Stream destination,
            CancellationToken cancellationToken)
        {
            await destination.WriteAsync(Encoding.UTF8.GetBytes(Payload), cancellationToken);
            return new ExportJobProducedArtifact(
                "GSTR1_27ABCDE1234F1Z5_042026.json",
                "application/json",
                $$"""{"gstFiguresHash":"{{FiguresHash}}"}""");
        }
    }

    private sealed class RecordingShopUpdatesNotifier : IShopUpdatesNotifier
    {
        public List<(string EventType, Guid ShopId, IReadOnlyCollection<Guid> ChangedIds)> Events { get; } = [];

        public Task NotifyShopUpdateAsync(
            string eventType,
            Guid shopId,
            IReadOnlyCollection<Guid> changedIds,
            DateTimeOffset occurredOn,
            CancellationToken cancellationToken = default)
        {
            Events.Add((eventType, shopId, changedIds));
            return Task.CompletedTask;
        }
    }
}
