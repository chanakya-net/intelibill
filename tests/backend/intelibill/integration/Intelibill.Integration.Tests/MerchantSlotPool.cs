using System.Globalization;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Options;
using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

[assembly: AssemblyFixture(typeof(Intelibill.Integration.Tests.MerchantSlotPoolFixture))]

namespace Intelibill.Integration.Tests;

/// <summary>
/// Assembly-scoped fixture that cleanly disposes every warm pooled merchant API host at assembly exit.
/// </summary>
public sealed class MerchantSlotPoolFixture : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => MerchantSlotPool.Shared.DisposeAsync();
}

/// <summary>
/// Process-wide pool of indexed execution slots (<c>0..Degree-1</c>). Each slot lazily boots one
/// warm <see cref="PooledMerchantHost"/> reused across tests that acquire the slot.
/// </summary>
internal sealed class MerchantSlotPool : IAsyncDisposable
{
    public static MerchantSlotPool Shared { get; } = new();

    private readonly IntegrationSlotPool _pool = new();
    private readonly MerchantExecutionSlot[] _slots =
        [.. Enumerable.Range(0, IntegrationParallelism.Degree).Select(static i => new MerchantExecutionSlot(i))];

    public async ValueTask<MerchantSlotLease> AcquireSlotAsync()
    {
        var lease = await _pool.AcquireAsync();
        return new MerchantSlotLease(lease, _slots[lease.Index]);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var slot in _slots)
        {
            await slot.DisposeAsync();
        }
    }
}

internal sealed class MerchantSlotLease(IntegrationSlotPool.Lease inner, MerchantExecutionSlot slot) : IDisposable
{
    public int Index => inner.Index;

    public bool IsReused => inner.IsReused;

    public MerchantExecutionSlot Slot => slot;

    public void Dispose() => inner.Dispose();
}

internal sealed class MerchantExecutionSlot(int index) : IAsyncDisposable
{
    private PooledMerchantHost? _warmHost;

    public int Index { get; } = index;

    public PooledMerchantHost GetOrCreateWarmHost()
    {
        _warmHost ??= new PooledMerchantHost();
        return _warmHost;
    }

    public async ValueTask DisposeAsync()
    {
        if (_warmHost is not null)
        {
            var host = _warmHost;
            _warmHost = null;
            await host.DisposeAsync();
        }
    }
}

/// <summary>The database one test owns, with the owner and runtime connection strings that reach it.</summary>
internal sealed record MerchantDatabaseBinding(string DatabaseName, string MigratorConnectionString, string RuntimeConnectionString);

/// <summary>
/// Mutable database binding read on every EF scope and health probe of a warm pooled merchant host.
/// Only one test owns a slot at a time; volatile reads/writes guarantee cross-thread visibility.
/// </summary>
internal sealed class SwappableMerchantDatabase(MerchantDatabaseBinding initial)
{
    private MerchantDatabaseBinding _current = initial;

    public string DatabaseName => Volatile.Read(ref _current).DatabaseName;

    public string MigratorConnectionString => Volatile.Read(ref _current).MigratorConnectionString;

    public string RuntimeConnectionString => Volatile.Read(ref _current).RuntimeConnectionString;

    public void Bind(MerchantDatabaseBinding binding) => Volatile.Write(ref _current, binding);
}

/// <summary>
/// The clock of a warm pooled merchant host. It reads the system clock until a test binds its own,
/// so a test that moves time no longer needs a host built around its clock.
/// </summary>
internal sealed class SwappableClock : TimeProvider
{
    private TimeProvider _current = System;

    public override TimeZoneInfo LocalTimeZone => Volatile.Read(ref _current).LocalTimeZone;

    public override long TimestampFrequency => Volatile.Read(ref _current).TimestampFrequency;

    public void Use(TimeProvider? clock) => Volatile.Write(ref _current, clock ?? System);

    public override DateTimeOffset GetUtcNow() => Volatile.Read(ref _current).GetUtcNow();

    public override long GetTimestamp() => Volatile.Read(ref _current).GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        Volatile.Read(ref _current).CreateTimer(callback, state, dueTime, period);
}

/// <summary>
/// Long-lived plain merchant <see cref="WebApplicationFactory{TEntryPoint}"/> kept warm inside one
/// <see cref="MerchantExecutionSlot"/>. Rebinds its database, clock and outside-request identity
/// before each test and restores them, with the mutable singleton options, when released.
/// </summary>
internal sealed class PooledMerchantHost : WebApplicationFactory<Program>
{
    private const string PlaceholderDatabase = "integration";

    private readonly Lock _clientGate = new();
    private readonly MerchantDatabaseBinding _placeholder;
    private readonly SwappableMerchantDatabase _database;
    private readonly SwappableClock _clock = new();

    private volatile bool _runtimeIdentityOutsideRequests;
    private TillOptionsSnapshot? _initialTillOptions;
    private SaleCancellationSnapshot? _initialCancellationOptions;

    public PooledMerchantHost()
    {
        var migrator = SharedPostgres.ConnectionStringFor(PlaceholderDatabase);
        _placeholder = new MerchantDatabaseBinding(PlaceholderDatabase, migrator, RestrictedRuntimeRole.ConnectionStringFor(migrator));
        _database = new SwappableMerchantDatabase(_placeholder);
    }

    public void Bind(MerchantDatabaseBinding database, TimeProvider? clock, bool runtimeIdentityOutsideRequests)
    {
        _database.Bind(database);
        _clock.Use(clock);
        _runtimeIdentityOutsideRequests = runtimeIdentityOutsideRequests;
        EnsureSnapshotsCaptured();
    }

    public HttpClient CreatePooledClient(WebApplicationFactoryClientOptions options)
    {
        lock (_clientGate)
        {
            return base.CreateClient(options);
        }
    }

    public void ResetAndUnbind()
    {
        if (_initialTillOptions is { } till)
        {
            var current = Services.GetRequiredService<IOptions<TillSessionOptions>>().Value;
            current.Enabled = till.Enabled;
            current.AllowedShopIds = [.. till.AllowedShopIds];
            current.MixedTenderEnabled = till.MixedTenderEnabled;
        }

        if (_initialCancellationOptions is { } cancellation)
        {
            var monitored = Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue;
            monitored.Enabled = cancellation.Enabled;
            monitored.AllowedShopIds = [.. cancellation.AllowedShopIds];

            var direct = Services.GetRequiredService<IOptions<SaleCancellationOptions>>().Value;
            direct.Enabled = cancellation.Enabled;
            direct.AllowedShopIds = [.. cancellation.AllowedShopIds];
        }

        _database.Bind(_placeholder);
        _clock.Use(null);
        _runtimeIdentityOutsideRequests = false;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ApiWebApplicationFactory.ConfigureMerchantWebHost(
            builder,
            SharedPostgres.Container,
            getDatabaseName: () => _database.DatabaseName,
            getMigratorConnectionString: () => _database.MigratorConnectionString,
            getRuntimeConnectionString: () => _database.RuntimeConnectionString,
            enableIdentityMail: true,
            enablePhoneAuth: true,
            maxPoolSize: null,
            runtimeIdentityOutsideRequests: () => _runtimeIdentityOutsideRequests,
            productionLockBudgets: false,
            enableRealtimeRevocationWorker: false,
            configureTestServices: ConfigureSwappableServices);
    }

    private void ConfigureSwappableServices(IServiceCollection services)
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(_clock);
        ConfigureSwappableHealthChecks(services, _database);
    }

    private void EnsureSnapshotsCaptured()
    {
        if (_initialTillOptions is not null)
        {
            return;
        }

        var till = Services.GetRequiredService<IOptions<TillSessionOptions>>().Value;
        _initialTillOptions = new TillOptionsSnapshot(till.Enabled, [.. till.AllowedShopIds], till.MixedTenderEnabled);

        var cancellation = Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue;
        _initialCancellationOptions = new SaleCancellationSnapshot(cancellation.Enabled, [.. cancellation.AllowedShopIds]);
    }

    private static void ConfigureSwappableHealthChecks(IServiceCollection services, SwappableMerchantDatabase database)
    {
        services.PostConfigure<HealthCheckServiceOptions>(options =>
        {
            var replaced = options.Registrations
                .Where(static r => r.Name is "postgres" or "identity-mail")
                .ToArray();
            foreach (var registration in replaced)
            {
                options.Registrations.Remove(registration);
                if (registration.Name == "postgres")
                {
                    options.Registrations.Add(new HealthCheckRegistration(
                        registration.Name,
                        _ => new SwappablePostgresHealthCheck(database),
                        registration.FailureStatus,
                        registration.Tags,
                        registration.Timeout));
                }
                else
                {
                    options.Registrations.Add(new HealthCheckRegistration(
                        registration.Name,
                        sp => new SwappableIdentityMailReadinessCheck(
                            sp.GetRequiredService<IIdentityMailOutbox>(),
                            database,
                            sp.GetRequiredService<IHostEnvironment>()),
                        registration.FailureStatus,
                        registration.Tags,
                        registration.Timeout));
                }
            }
        });
    }

    private sealed record TillOptionsSnapshot(bool Enabled, Guid[] AllowedShopIds, bool MixedTenderEnabled);

    private sealed record SaleCancellationSnapshot(bool Enabled, Guid[] AllowedShopIds);

    private sealed class SwappablePostgresHealthCheck(SwappableMerchantDatabase database) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await using var connection = new NpgsqlConnection(database.RuntimeConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand("SELECT 1", connection);
                await command.ExecuteScalarAsync(cancellationToken);
                return HealthCheckResult.Healthy();
            }
            catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                return HealthCheckResult.Unhealthy("PostgreSQL is not reachable.", exception);
            }
        }
    }

    private sealed class SwappableIdentityMailReadinessCheck(
        IIdentityMailOutbox outbox,
        SwappableMerchantDatabase database,
        IHostEnvironment environment) : IHealthCheck
    {
        private const int MaxAttempts = 5;
        private static readonly TimeSpan BacklogThreshold = TimeSpan.FromMinutes(5);

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            if (!outbox.Enabled)
            {
                return environment.IsDevelopment() || environment.IsEnvironment("Testing")
                    ? HealthCheckResult.Degraded("Identity mail delivery is not configured.")
                    : HealthCheckResult.Unhealthy("Identity mail delivery is not configured.");
            }

            try
            {
                await using var connection = new NpgsqlConnection(database.RuntimeConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand("""
                    SELECT count(*) FILTER (WHERE attempts >= $1),
                           coalesce(extract(epoch FROM now() - min(created_at) FILTER (WHERE attempts < $1)), 0)
                    FROM identity_mail
                    WHERE completed_at IS NULL AND expires_at > now()
                    """, connection);
                command.Parameters.AddWithValue(MaxAttempts);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                await reader.ReadAsync(cancellationToken);
                var exhausted = reader.GetInt64(0);
                var oldestPending = TimeSpan.FromSeconds(
                    Convert.ToDouble(reader.GetValue(1), CultureInfo.InvariantCulture));
                var data = new Dictionary<string, object>
                {
                    ["exhausted"] = exhausted,
                    ["oldestPendingSeconds"] = (long)oldestPending.TotalSeconds,
                };
                if (exhausted > 0)
                {
                    return HealthCheckResult.Degraded("Identity mail has messages that exhausted their delivery attempts.", data: data);
                }

                if (oldestPending > BacklogThreshold)
                {
                    return HealthCheckResult.Degraded("Identity mail delivery is behind.", data: data);
                }

                return HealthCheckResult.Healthy(data: data);
            }
            catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                return HealthCheckResult.Degraded("Identity mail queue state is unavailable.");
            }
        }
    }
}
