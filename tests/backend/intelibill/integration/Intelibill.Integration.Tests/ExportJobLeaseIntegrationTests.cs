using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class ExportJobLeaseIntegrationTests(PostgreSqlTestFixture fixture)
{
    [Fact]
    public async Task LeaseRenewal_ExtendsOnlyTheClaimHoldingTheRecordedAttempt()
    {
        var producer = new DelegatingGstr1Producer((_, _) => Task.CompletedTask);
        await using var factory = await CreateFactoryAsync(producer);
        var (shopId, jobId) = await EnqueueAndClaimAsync(factory, "lease-renew");
        var before = await ReadJobAsync(factory, shopId, jobId);

        await using var scope = factory.Services.CreateAsyncScope();
        var keeper = scope.ServiceProvider.GetRequiredService<ExportJobLeaseKeeper>();

        Assert.False(await keeper.TryRenewAsync(new ExportJobLease(shopId, jobId, 2), CancellationToken.None));
        Assert.Equal(before.LeaseExpiresAt, (await ReadJobAsync(factory, shopId, jobId)).LeaseExpiresAt);

        await Task.Delay(TimeSpan.FromMilliseconds(20));
        Assert.True(await keeper.TryRenewAsync(new ExportJobLease(shopId, jobId, 1), CancellationToken.None));
        var renewed = await ReadJobAsync(factory, shopId, jobId);
        Assert.Equal(ExportJobState.Running, renewed.State);
        Assert.True(renewed.LeaseExpiresAt > before.LeaseExpiresAt);
    }

    [Fact]
    public async Task Runner_LeavesAJobReclaimedDuringProductionToTheNewClaim()
    {
        ApiWebApplicationFactory? host = null;
        var producer = new DelegatingGstr1Producer(async (context, _) =>
        {
            // Another replica's sweep reclaimed the job while this run was still producing.
            await SetAttemptAsync(host!, context.ShopId, context.JobId, attempt: 2);
        });
        await using var factory = await CreateFactoryAsync(producer);
        host = factory;
        var (shopId, jobId) = await EnqueueAndClaimAsync(factory, "lease-reclaimed");

        await RunAsync(factory, shopId, jobId, CancellationToken.None);

        var job = await ReadJobAsync(factory, shopId, jobId);
        Assert.Equal(ExportJobState.Running, job.State);
        Assert.Equal(2, job.AttemptCount);
        Assert.Null(job.StorageKey);
        Assert.Null(job.ErrorCode);
    }

    [Fact]
    public async Task Runner_ReturnsTheJobToTheQueueWithoutSpendingAnAttemptOnShutdown()
    {
        using var shutdown = new CancellationTokenSource();
        var producer = new DelegatingGstr1Producer(async (_, token) =>
        {
            await shutdown.CancelAsync();
            token.ThrowIfCancellationRequested();
        });
        await using var factory = await CreateFactoryAsync(producer);
        var (shopId, jobId) = await EnqueueAndClaimAsync(factory, "lease-shutdown");

        var staging = factory.Services.GetRequiredService<IOptions<FileStorageOptions>>().Value.ResolveTempDirectory();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(factory, shopId, jobId, shutdown.Token));

        Assert.Empty(Directory.EnumerateFiles(staging, $"{jobId:N}-*.tmp"));

        var job = await ReadJobAsync(factory, shopId, jobId);
        Assert.Equal(ExportJobState.Queued, job.State);
        Assert.Equal(0, job.AttemptCount);
        Assert.Null(job.LeaseExpiresAt);
    }

    [Fact]
    public async Task ClaimableShopLookup_ReturnsOnlyShopsWithDueJobsAndRefusesTenantCallers()
    {
        var producer = new DelegatingGstr1Producer((_, _) => Task.CompletedTask);
        await using var factory = await CreateFactoryAsync(producer);
        var (busyShop, _) = await EnqueueAsync(factory, "lookup-busy");
        using var idleClient = CreateClient(factory);
        var (idleShop, _) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(idleClient, "lookup-idle");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = DateTimeOffset.UtcNow;

        var due = await ReadClaimableShopsAsync(db, now);
        Assert.Contains(busyShop, due);
        Assert.DoesNotContain(idleShop, due);

        await using var transaction = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(busyShop, CancellationToken.None);
        Assert.Empty(await ReadClaimableShopsAsync(db, now));
    }

    [Fact]
    public async Task OverlappingSweepClaimersLockAndClaimDifferentJobsInTheSameShop()
    {
        var gate = new ClaimLockGate();
        var producer = new DelegatingGstr1Producer((_, _) => Task.CompletedTask);
        await using var factory = await CreateFactoryAsync(producer, gate);
        using var client = CreateClient(factory);
        var (shop, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "overlapping-claims");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var ids = new List<Guid>();
        for (var index = 0; index < 2; index++)
        {
            using var response = await client.PostAsJsonAsync("/api/exports/jobs", new
            {
                operationKey = $"overlapping-claim-{index}",
                kind = "Gstr1",
                parameters = new { returnType = "gstr1", period = "2026-04", format = "json" }
            });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            ids.Add((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        }

        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        gate.BlockContext = firstScope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ContextId.InstanceId;
        var first = firstScope.ServiceProvider.GetRequiredService<ExportJobClaimer>()
            .ClaimNextAcrossShopsAsync(CancellationToken.None);
        (Guid ShopId, Guid JobId)? second;
        try
        {
            await gate.Locked.Task.WaitAsync(TimeSpan.FromSeconds(10));
            second = await secondScope.ServiceProvider.GetRequiredService<ExportJobClaimer>()
                .ClaimNextAcrossShopsAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            gate.Continue.TrySetResult();
            await first;
        }

        var firstClaim = Assert.IsType<(Guid ShopId, Guid JobId)>(await first);
        var secondClaim = Assert.IsType<(Guid ShopId, Guid JobId)>(second);
        Assert.Equal(shop, firstClaim.ShopId);
        Assert.Equal(shop, secondClaim.ShopId);
        Assert.Equal(ids.Order(), new[] { firstClaim.JobId, secondClaim.JobId }.Order());
        Assert.NotEqual(firstClaim.JobId, secondClaim.JobId);
        Assert.Equal(1, (await ReadJobAsync(factory, shop, firstClaim.JobId)).AttemptCount);
        Assert.Equal(1, (await ReadJobAsync(factory, shop, secondClaim.JobId)).AttemptCount);
    }

    private sealed class ClaimLockGate : DbCommandInterceptor
    {
        internal Guid BlockContext { get; set; }
        internal TaskCompletionSource Locked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ContextId.InstanceId == BlockContext
                && command.CommandText.Contains("intelibill:lock:for-update-skip-locked", StringComparison.Ordinal))
            {
                Locked.TrySetResult();
                await Continue.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private static Task<List<Guid>> ReadClaimableShopsAsync(ApplicationDbContext db, DateTimeOffset now) =>
        db.Database
            .SqlQuery<Guid>($"SELECT shop_id AS \"Value\" FROM public.claimable_export_job_shops({now}, {Guid.Empty})")
            .ToListAsync();

    private async Task<ApiWebApplicationFactory> CreateFactoryAsync(IExportStreamingProducer producer, IInterceptor? interceptor = null)
    {
        var factory = new ApiWebApplicationFactory(
            fixture,
            configureTestServices: services =>
            {
                if (interceptor is not null)
                {
                    services.AddSingleton(interceptor);
                }

                services.RemoveAll<IExportStreamingProducer>();
                services.AddSingleton(producer);
                services.RemoveAll<IShopUpdatesNotifier>();
                services.AddSingleton<IShopUpdatesNotifier, SilentShopUpdatesNotifier>();
            });
        await factory.InitializeAsync();
        return factory;
    }

    private static async Task<(Guid ShopId, Guid JobId)> EnqueueAsync(ApiWebApplicationFactory factory, string prefix)
    {
        using var client = CreateClient(factory);
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, prefix);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new
            {
                operationKey = $"{prefix}-op",
                kind = "Gstr1",
                parameters = new { returnType = "gstr1", period = "2026-04", format = "json" },
            });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var jobId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        return (shopId, jobId);
    }

    private static async Task<(Guid ShopId, Guid JobId)> EnqueueAndClaimAsync(
        ApiWebApplicationFactory factory,
        string prefix)
    {
        var (shopId, jobId) = await EnqueueAsync(factory, prefix);
        await using var scope = factory.Services.CreateAsyncScope();
        var claimer = scope.ServiceProvider.GetRequiredService<ExportJobClaimer>();
        Assert.True(await claimer.TryClaimSpecificAsync(shopId, jobId, CancellationToken.None));
        return (shopId, jobId);
    }

    private static async Task RunAsync(
        ApiWebApplicationFactory factory,
        Guid shopId,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<IExportJobRunner>();
        await runner.RunClaimedJobAsync(shopId, jobId, cancellationToken);
    }

    private static async Task SetAttemptAsync(ApiWebApplicationFactory factory, Guid shopId, Guid jobId, int attempt)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shopId, CancellationToken.None);
        await db.ExportJobs
            .Where(job => job.ShopId == shopId && job.Id == jobId)
            .ExecuteUpdateAsync(updates => updates.SetProperty(job => job.AttemptCount, attempt));
        await transaction.CommitAsync();
    }

    private static async Task<ExportJobSnapshot> ReadJobAsync(
        ApiWebApplicationFactory factory,
        Guid shopId,
        Guid jobId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shopId, CancellationToken.None);
        var job = await db.ExportJobs.AsNoTracking().SingleAsync(row => row.ShopId == shopId && row.Id == jobId);
        return new ExportJobSnapshot(job.State, job.AttemptCount, job.LeaseExpiresAt, job.StorageKey, job.ErrorCode);
    }

    private static HttpClient CreateClient(ApiWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    private sealed record ExportJobSnapshot(
        ExportJobState State,
        int AttemptCount,
        DateTimeOffset? LeaseExpiresAt,
        string? StorageKey,
        string? ErrorCode);

    private sealed class DelegatingGstr1Producer(
        Func<ExportJobExecutionContext, CancellationToken, Task> onProduce) : IExportStreamingProducer
    {
        public ExportJobKind Kind => ExportJobKind.Gstr1;

        public async Task<ErrorOr<ExportJobProducedArtifact>> ProduceAsync(
            ExportJobExecutionContext context,
            Stream destination,
            CancellationToken cancellationToken)
        {
            var payload = Encoding.UTF8.GetBytes("""{"fp":"042026"}""");
            await destination.WriteAsync(payload.AsMemory(0, 1), cancellationToken);
            await onProduce(context, cancellationToken);
            await destination.WriteAsync(payload.AsMemory(1), cancellationToken);
            return new ExportJobProducedArtifact("GSTR1.json", "application/json", null);
        }
    }

    private sealed class SilentShopUpdatesNotifier : IShopUpdatesNotifier
    {
        public Task NotifyShopUpdateAsync(
            string eventType,
            Guid shopId,
            IReadOnlyCollection<Guid> changedIds,
            DateTimeOffset occurredOn,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
