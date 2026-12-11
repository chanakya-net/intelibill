using System.Globalization;
using System.Net;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Data;
using Intelibill.Tests.Integration;
using JasperFx;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

namespace Intelibill.Integration.Tests;

public sealed class ApiWebApplicationFactory(
    PostgreSqlTestFixture? fixture = null,
    Action<IServiceCollection>? configureTestServices = null,
    bool enableIdentityMail = true,
    bool enablePhoneAuth = true,
    int? maxPoolSize = null,
    bool runtimeIdentityOutsideRequests = false,
    bool productionLockBudgets = false,
    string? databaseName = null,
    bool enableRealtimeRevocationWorker = false,
    Action? onInitialized = null,
    TimeProvider? clock = null) : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly HashSet<string> DisabledBackgroundWorkers = new(StringComparer.Ordinal)
    {
        "IdentityMailWorker",
        "IdentitySmsWorker",
        "PendingInvitationUserCleanupWorker",
        "LeasedHttpDeliveryWorker",
        "ShopRegistrationWorker",
        "TrialActivationDeliveryWorker",
        "ShopAffiliationDeliveryWorker",
        "RateLimitBucketCleanupWorker",
        "BillingChangeHintListener",
        "ExportJobWorker",
        "ExportJobRetentionWorker",
        "GstCatalogueScanWorker",
        "AuditShipperWorker",
    };

    private readonly Lock _clientGate = new();
    private readonly Action<IServiceCollection>? _configureTestServices = configureTestServices;
    private readonly bool _usesExternalDatabase = databaseName is not null;

    private PostgreSqlContainer? _localContainer;
    private MerchantSlotLease? _slotLease;
    private PooledMerchantHost? _pooledHost;
    private string? _databaseName = databaseName;
    private bool _ownsDatabase;
    private int _cleanupStarted;

    private PostgreSqlContainer DbContainer =>
        (fixture is null ? _localContainer : SharedPostgres.Container)
        ?? throw new InvalidOperationException("Container not initialized.");

    // A warm host can take this test's database, clock and outside-request identity, because it
    // reads all three on every use. Anything fixed when a host is built needs a host of its own.
    private bool CanUsePooledHost =>
        fixture is not null
        && !_usesExternalDatabase
        && _configureTestServices is null
        && enableIdentityMail
        && enablePhoneAuth
        && maxPoolSize is null
        && !productionLockBudgets
        && !enableRealtimeRevocationWorker
        && RuntimePooler is null;

    /// <summary>
    /// The database this host targets. Pass this to secondary replica hosts via <c>databaseName</c>
    /// so they share the same isolated test database without claiming a second execution slot.
    /// </summary>
    public string DatabaseName =>
        fixture is null
            ? "integration"
            : _databaseName ?? throw new InvalidOperationException(
                "ApiWebApplicationFactory must be initialized (or constructed with databaseName) before use.");

    /// <summary>
    /// Owner identity: applies migrations and backs the DbContext a test resolves
    /// outside a request, so assertions about rows the policies hide are possible.
    /// </summary>
    public string MigratorConnectionString =>
        fixture is null
            ? DbContainer.GetConnectionString()
            : SharedPostgres.ConnectionStringFor(DatabaseName);

    /// <summary>
    /// What every API request authenticates as: DML only, no ownership, no
    /// BYPASSRLS — the same shape as the deployed runtime identity.
    /// </summary>
    public string RuntimeConnectionString
    {
        get
        {
            var direct = RestrictedRuntimeRole.ConnectionStringFor(MigratorConnectionString, maxPoolSize);
            if (RuntimePooler is not { } pooler)
            {
                return direct;
            }

            // Behind a transaction-mode pooler a client connection is not one server session,
            // so there is nothing to reset on close and prepared statements cannot span sessions.
            return new Npgsql.NpgsqlConnectionStringBuilder(direct)
            {
                Host = pooler.Host,
                Port = pooler.Port,
                NoResetOnClose = true,
                MaxAutoPrepare = 0,
            }.ConnectionString;
        }
    }

    /// <summary>
    /// When set, API requests reach PostgreSQL through this connection pooler instead of directly. The owner
    /// identity a test inspects rows with stays on the direct connection.
    /// </summary>
    public (string Host, int Port)? RuntimePooler { get; init; }

    public override IServiceProvider Services =>
        _pooledHost is not null ? _pooledHost.Services : base.Services;

    public new TestServer Server =>
        _pooledHost is not null ? _pooledHost.Server : base.Server;

    public new HttpClient CreateClient() => CreateClient(ClientOptions);

    public new HttpClient CreateClient(WebApplicationFactoryClientOptions options)
    {
        // The base class keeps its clients in a plain list. Tests that open several
        // clients at once would corrupt it and fail later, on dispose.
        HttpClient client;
        if (_pooledHost is not null)
        {
            client = _pooledHost.CreatePooledClient(options);
        }
        else
        {
            lock (_clientGate)
            {
                client = base.CreateClient(options);
            }
        }

        IdentityTestMailbox.Factories.Add(client, this);
        return client;
    }

    public async ValueTask InitializeAsync()
    {
        if (fixture is not null)
        {
            await InitializeSharedAsync();
            return;
        }

        _localContainer = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("integration")
            .WithUsername("integration")
            .WithPassword("integration")
            .Build();
        await _localContainer.StartAsync();

        await RestrictedRuntimeRole.EnsureAsync(MigratorConnectionString);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(MigratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        await using var context = new ApplicationDbContext(options);
        await context.Database.MigrateAsync();

        // Privileges are database objects, granted once the schema exists.
        await RestrictedRuntimeRole.GrantAsync(MigratorConnectionString);
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _cleanupStarted, 1) != 0)
        {
            return;
        }

        UnbindPooledHost();
        await base.DisposeAsync();
        await ReleaseOwnedResourcesAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _cleanupStarted, 1) == 0)
        {
            UnbindPooledHost();
            base.Dispose(disposing);
            Task.Run(() => ReleaseOwnedResourcesAsync().AsTask()).GetAwaiter().GetResult();
            return;
        }

        base.Dispose(disposing);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ConfigureMerchantWebHost(
            builder,
            DbContainer,
            getDatabaseName: () => DatabaseName,
            getMigratorConnectionString: () => MigratorConnectionString,
            getRuntimeConnectionString: () => RuntimeConnectionString,
            enableIdentityMail: enableIdentityMail,
            enablePhoneAuth: enablePhoneAuth,
            maxPoolSize: maxPoolSize,
            runtimeIdentityOutsideRequests: () => runtimeIdentityOutsideRequests,
            productionLockBudgets: productionLockBudgets,
            enableRealtimeRevocationWorker: enableRealtimeRevocationWorker,
            configureTestServices: ConfigureOwnTestServices);
    }

    internal static void ConfigureMerchantWebHost(
        IWebHostBuilder builder,
        PostgreSqlContainer container,
        Func<string> getDatabaseName,
        Func<string> getMigratorConnectionString,
        Func<string> getRuntimeConnectionString,
        bool enableIdentityMail,
        bool enablePhoneAuth,
        int? maxPoolSize,
        Func<bool> runtimeIdentityOutsideRequests,
        bool productionLockBudgets,
        bool enableRealtimeRevocationWorker,
        Action<IServiceCollection>? configureTestServices)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            ConfigureAppSettings(
                configBuilder,
                container,
                getDatabaseName(),
                getRuntimeConnectionString(),
                enableIdentityMail,
                enablePhoneAuth,
                maxPoolSize,
                productionLockBudgets);
        });

        builder.ConfigureServices(services =>
        {
            ConfigureServicesCore(
                services,
                getMigratorConnectionString,
                getRuntimeConnectionString,
                runtimeIdentityOutsideRequests,
                enableRealtimeRevocationWorker,
                configureTestServices);
        });
    }

    private async ValueTask InitializeSharedAsync()
    {
        await SharedPostgres.StartAsync();

        if (_usesExternalDatabase)
        {
            return;
        }

        if (_ownsDatabase)
        {
            return;
        }

        _slotLease = await MerchantSlotPool.Shared.AcquireSlotAsync();
        var leasedName = "it_" + Guid.NewGuid().ToString("N");
        try
        {
            await SharedPostgres.CreateFromTemplateAsync(leasedName);
            _databaseName = leasedName;
            _ownsDatabase = true;

            if (CanUsePooledHost && !_slotLease.IsReused)
            {
                _pooledHost = _slotLease.Slot.GetOrCreateWarmHost();
                _pooledHost.Bind(
                    new MerchantDatabaseBinding(_databaseName, MigratorConnectionString, RuntimeConnectionString),
                    clock,
                    runtimeIdentityOutsideRequests);
            }

            onInitialized?.Invoke();
        }
        catch
        {
            await ReleaseOwnedResourcesAsync();
            throw;
        }
    }

    private void ConfigureOwnTestServices(IServiceCollection services)
    {
        if (clock is not null)
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton(clock);
        }

        _configureTestServices?.Invoke(services);
    }

    private void UnbindPooledHost()
    {
        if (_pooledHost is not null)
        {
            var host = _pooledHost;
            _pooledHost = null;
            host.ResetAndUnbind();
        }
    }

    private async ValueTask ReleaseOwnedResourcesAsync()
    {
        try
        {
            if (_ownsDatabase && _databaseName is not null)
            {
                _ownsDatabase = false;
                await SharedPostgres.DropAsync(_databaseName, maxPoolSize);
            }

            if (_localContainer is not null)
            {
                await _localContainer.StopAsync();
            }
        }
        finally
        {
            _slotLease?.Dispose();
            _slotLease = null;
        }
    }

    private static void ConfigureAppSettings(
        IConfigurationBuilder configBuilder,
        PostgreSqlContainer container,
        string database,
        string runtimeConnectionString,
        bool enableIdentityMail,
        bool enablePhoneAuth,
        int? maxPoolSize,
        bool productionLockBudgets)
    {
        configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:BaseUrl"] = "https://inventory.test",
            ["Email:Enabled"] = enableIdentityMail.ToString(),
            ["Email:Host"] = "localhost",
            ["Email:Port"] = "1025",
            ["Email:LocalCapture"] = "true",
            ["Email:FromEmail"] = "tests@intelibill.test",
            ["Email:FromName"] = "Integration tests",
            ["Identity:OutboxKey"] = IdentityTestMailbox.Key,
            ["Identity:PhoneCodeKey"] = IdentityTestPhone.CodeKey,
            ["PhoneAuth:Enabled"] = enablePhoneAuth.ToString(),
            ["PhoneAuth:LocalCapture"] = "true",
            ["ConnectionStrings:DefaultConnection"] = runtimeConnectionString,
            ["Database:Host"] = container.Hostname,
            ["Database:Port"] = container.GetMappedPublicPort(5432).ToString(CultureInfo.InvariantCulture),
            ["Database:Database"] = database,
            ["Database:Username"] = RestrictedRuntimeRole.Name,
            ["Database:Password"] = RestrictedRuntimeRole.Password,
            ["Jwt:Secret"] = "integration-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "inventory.ai.integration",
            ["Jwt:Audience"] = "inventory.ai.integration",
            ["Jwt:AccessTokenExpiryMinutes"] = "15",
            ["Jwt:RefreshTokenExpiryDays"] = "7",
            ["RateLimiting:BucketKey"] = RateLimitTestPeers.BucketKey,
            ["Audit:Provider"] = "Disabled",
        });

        // Tests that measure a lock budget itself keep production's values.
        if (!productionLockBudgets)
        {
            configBuilder.AddInMemoryCollection(TestDatabaseBudgets.Merchant);
        }

        if (maxPoolSize is not null)
        {
            configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:MaxPoolSize"] = maxPoolSize.Value.ToString(CultureInfo.InvariantCulture),
            });
        }
    }

    private static void ConfigureServicesCore(
        IServiceCollection services,
        Func<string> getMigratorConnectionString,
        Func<string> getRuntimeConnectionString,
        Func<bool> runtimeIdentityOutsideRequests,
        bool enableRealtimeRevocationWorker,
        Action<IServiceCollection>? configureTestServices)
    {
        ConfigureTestDbContext(services, getMigratorConnectionString, getRuntimeConnectionString, runtimeIdentityOutsideRequests);

        services.RemoveAll<IDistributedCache>();
        services.AddSingleton<IDistributedCache, NoOpDistributedCache>();

        // What the no-op cache gave every test before the limiter had a store of its own: no
        // limit at all, so a suite that signs in hundreds of times is not measuring the
        // limiter. Tests about rate limiting put PostgresRateLimitStore back.
        services.RemoveAll<IAtomicRateLimitStore>();
        services.AddSingleton<IAtomicRateLimitStore, UnlimitedRateLimitStore>();
        services.AddSingleton<IStartupFilter, RateLimitTestPeers.StartupFilter>();

        FastPasswordHashing.Use(services);
        services.ConfigureHttpClientDefaults(http => http.SetHandlerLifetime(Timeout.InfiniteTimeSpan));

        services.AddHttpClient("OtlpTraceExporter")
            .ConfigurePrimaryHttpMessageHandler(static () => new NoOpOtlpHandler());
        services.AddHttpClient("OtlpMetricExporter")
            .ConfigurePrimaryHttpMessageHandler(static () => new NoOpOtlpHandler());

        RemoveBackgroundWorkers(services, enableRealtimeRevocationWorker);
        services.RemoveAll<IEmailService>();
        services.AddSingleton<IEmailService, TestEmailService>();

        if (PregeneratedHandlers.Enabled)
        {
            // Same mode as the deployed image: load the handler classes that
            // `codegen write` compiled into the API instead of compiling them
            // again with Roslyn in every host this suite starts.
            services.CritterStackDefaults(options =>
            {
                options.Development.GeneratedCodeMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
                options.Development.AssertAllPreGeneratedTypesExist = true;
            });
        }

        configureTestServices?.Invoke(services);
    }

    private static void ConfigureTestDbContext(
        IServiceCollection services,
        Func<string> getMigratorConnectionString,
        Func<string> getRuntimeConnectionString,
        Func<bool> runtimeIdentityOutsideRequests)
    {
        services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
        services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
        services.RemoveAll<ApplicationDbContext>();

        services.AddDbContext<ApplicationDbContext>((sp, options) =>
        {
            // Requests authenticate as the restricted runtime role, so row-level
            // security is enforced over the whole API surface exactly as it is in
            // a deployed environment. A DbContext resolved outside a request — a
            // test's own inspection scope — stays on the owner identity, because
            // proving that a foreign shop's row was *not* read or changed needs a
            // view the policies do not filter. A test that is about the runtime
            // identity itself, rather than about inspecting rows, asks for it
            // everywhere with runtimeIdentityOutsideRequests: without that, it
            // would run against the owner's pool and prove nothing.
            var httpContextAccessor = sp.GetService<IHttpContextAccessor>();
            var connectionString = runtimeIdentityOutsideRequests() || httpContextAccessor?.HttpContext is not null
                ? getRuntimeConnectionString()
                : getMigratorConnectionString();

            options.UseNpgsql(connectionString)
                .AddInterceptors(sp.GetServices<IInterceptor>())
                .UseSnakeCaseNamingConvention()
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        });
    }

    private static void RemoveBackgroundWorkers(IServiceCollection services, bool enableRealtimeRevocationWorker)
    {
        foreach (var descriptor in services.Where(descriptor =>
            descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType?.Name is { } name
            && (DisabledBackgroundWorkers.Contains(name)
                || (!enableRealtimeRevocationWorker && name == "RealtimeRevocationWorker"))).ToArray())
        {
            services.Remove(descriptor);
        }
    }
}

internal sealed class NoOpOtlpHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
}

internal sealed class NoOpDistributedCache : IDistributedCache
{
    public byte[]? Get(string key) => null;
    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult<byte[]?>(null);
    public void Refresh(string key) { }
    public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
    public void Remove(string key) { }
    public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { }
    public Task SetAsync(
        string key,
        byte[] value,
        DistributedCacheEntryOptions options,
        CancellationToken token = default) => Task.CompletedTask;
}

internal sealed class UnlimitedRateLimitStore : IAtomicRateLimitStore
{
    public Task<RateDecision> AcquireAsync(IReadOnlyList<RateBudget> budgets, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(new RateDecision(true, budgets[0].Limit, budgets[0].Limit, now.AddSeconds(budgets[0].WindowSeconds), null));

    public Task<int> DeleteExpiredAsync(DateTimeOffset now, int batchSize, CancellationToken ct) => Task.FromResult(0);
}

/// <summary>
/// The test server has no socket, so every request arrives from no address at all. A test that
/// needs callers on different addresses names one in <see cref="Header"/>; it becomes the
/// connection's remote address before forwarded-header processing runs, exactly where a real
/// peer address would be.
/// </summary>
internal static class RateLimitTestPeers
{
    public const string Header = "X-Test-Peer";

    // Public fixture key only; not a deployment secret.
    public const string BucketKey = "cmF0ZS1saW1pdC10ZXN0LWJ1Y2tldC1rZXktMzJieXQ=";

    internal sealed class StartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(Header, out var peer) && IPAddress.TryParse(peer, out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                await nextMiddleware();
            });
            next(app);
        };
    }
}

internal sealed class TestEmailService : IEmailService
{
    public Task SendIdentityAsync(string toEmail, string subject, string body, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
