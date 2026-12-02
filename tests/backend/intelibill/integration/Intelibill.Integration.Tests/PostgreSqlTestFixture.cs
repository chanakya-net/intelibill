using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Intelibill.Infrastructure.Data;
using Intelibill.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Shared entry point for the test run's PostgreSQL container (<see cref="SharedPostgres"/>).
/// Individual tests own their own databases through <see cref="ApiWebApplicationFactory"/> or
/// <see cref="AcquireDatabaseAsync"/> so methods across and within classes run safely in parallel.
/// </summary>
public class PostgreSqlTestFixture : IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await SharedPostgres.StartAsync();

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Leases one execution slot and clones a fresh migrated database from that slot's template.
    /// Disposing the lease drops the database with targeted pool clearing and releases the slot.
    /// </summary>
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Tests acquire per-test databases through the injected collection fixture.")]
    public async ValueTask<MerchantDatabaseLease> AcquireDatabaseAsync()
    {
        await SharedPostgres.StartAsync();
        var slotLease = await MerchantSlotPool.Shared.AcquireSlotAsync();
        var databaseName = "it_" + Guid.NewGuid().ToString("N");
        try
        {
            await SharedPostgres.CreateFromTemplateAsync(databaseName, slotLease.Index);
            return new MerchantDatabaseLease(slotLease, databaseName);
        }
        catch
        {
            slotLease.Dispose();
            throw;
        }
    }
}

/// <summary>
/// Owns a freshly cloned integration database and the execution slot backing it for one test.
/// </summary>
public sealed class MerchantDatabaseLease : IAsyncDisposable, IDisposable
{
    private readonly MerchantSlotLease _slotLease;
    private int _disposed;

    internal MerchantDatabaseLease(MerchantSlotLease slotLease, string databaseName)
    {
        _slotLease = slotLease;
        DatabaseName = databaseName;
        MigratorConnectionString = SharedPostgres.ConnectionStringFor(databaseName);
        RuntimeConnectionString = RestrictedRuntimeRole.ConnectionStringFor(MigratorConnectionString);
    }

    public string DatabaseName { get; }

    public string MigratorConnectionString { get; }

    public string RuntimeConnectionString { get; }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            await SharedPostgres.DropAsync(DatabaseName);
        }
        finally
        {
            _slotLease.Dispose();
            GC.SuppressFinalize(this);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            Task.Run(() => SharedPostgres.DropAsync(DatabaseName)).GetAwaiter().GetResult();
        }
        finally
        {
            _slotLease.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}

/// <summary>
/// The single PostgreSQL server of a test run and the migrated template database
/// every test database is copied from. Started on first use, removed with the test
/// process by Testcontainers' resource reaper.
/// </summary>
internal static class SharedPostgres
{
    private const string TemplateDatabase = "integration_template";

    private static readonly Lazy<Task> Started = new(StartCoreAsync, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly ConcurrentDictionary<int, Lazy<Task>> SlotTemplates = new();

    // Durability is switched off and the data directory lives in memory: nothing in
    // this server outlives the run, and creating or dropping a database is the most
    // frequent thing the suite asks of it.
    public static PostgreSqlContainer Container { get; } = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("integration")
        .WithUsername("integration")
        .WithPassword("integration")
        .WithTmpfsMount("/var/lib/postgresql/data")
        .WithCommand(
            "-c", "fsync=off",
            "-c", "synchronous_commit=off",
            "-c", "full_page_writes=off",
            "-c", "max_connections=500")
        .Build();

    public static Task StartAsync() => Started.Value;

    public static string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(Container.GetConnectionString()) { Database = database }.ConnectionString;

    public static async Task CreateFromTemplateAsync(string database, int? slotIndex = null)
    {
        var sourceTemplate = slotIndex is { } slot
            ? await EnsureSlotTemplateAsync(slot)
            : TemplateDatabase;
        await ExecuteAdminAsync($"CREATE DATABASE \"{database}\" TEMPLATE {sourceTemplate}");
    }

    public static async Task DropAsync(string database, int? maxPoolSize = null)
    {
        var migrator = ConnectionStringFor(database);
        ClearPoolFor(migrator);
        ClearPoolFor(RestrictedRuntimeRole.ConnectionStringFor(migrator));
        if (maxPoolSize is not null)
        {
            ClearPoolFor(RestrictedRuntimeRole.ConnectionStringFor(migrator, maxPoolSize));
        }

        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
    }

    public static void ClearPoolFor(string connectionString)
    {
        using var probe = new NpgsqlConnection(connectionString);
        NpgsqlConnection.ClearPool(probe);
    }

    private static async Task<string> EnsureSlotTemplateAsync(int slotIndex)
    {
        var slotTemplate = $"{TemplateDatabase}_s{slotIndex}";
        var lazy = SlotTemplates.GetOrAdd(
            slotIndex,
            _ => new Lazy<Task>(() => CloneSlotTemplateAsync(slotTemplate), LazyThreadSafetyMode.ExecutionAndPublication));
        await lazy.Value;
        return slotTemplate;
    }

    private static async Task CloneSlotTemplateAsync(string slotTemplate)
    {
        await ExecuteAdminAsync($"CREATE DATABASE {slotTemplate} TEMPLATE {TemplateDatabase}");
        await ExecuteAdminAsync($"ALTER DATABASE {slotTemplate} WITH ALLOW_CONNECTIONS false IS_TEMPLATE true");
    }

    private static async Task StartCoreAsync()
    {
        await Container.StartAsync();

        var admin = Container.GetConnectionString();
        await RestrictedRuntimeRole.EnsureAsync(admin);
        await ExecuteAdminAsync($"CREATE DATABASE {TemplateDatabase}");

        // Unpooled: a session left open on the template would refuse every copy.
        var template = new NpgsqlConnectionStringBuilder(admin) { Database = TemplateDatabase, Pooling = false }.ConnectionString;
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(template)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var context = new ApplicationDbContext(options))
        {
            await context.Database.MigrateAsync();
        }

        // Privileges are database objects, so each copy inherits them.
        await RestrictedRuntimeRole.GrantAsync(template);
        await ExecuteAdminAsync($"ALTER DATABASE {TemplateDatabase} WITH ALLOW_CONNECTIONS false IS_TEMPLATE true");
    }

    private static async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public class IntegrationTestGroup : ICollectionFixture<PostgreSqlTestFixture>
{
    public const string Name = "Integration Tests";
}

/// <summary>
/// For the few classes that cannot share the machine with other classes: those that
/// observe state the whole test process shares (Serilog's static logger, which every
/// started API host replaces), and those whose assertions are short wall-clock windows
/// ("a live notification arrives within two seconds", "nothing arrives for two
/// seconds"), which a busy CI runner stretches. xUnit runs this collection alone,
/// after the parallel classes have finished.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class SerialIntegrationTestGroup : ICollectionFixture<PostgreSqlTestFixture>
{
    public const string Name = "Integration Tests (serial)";
}
