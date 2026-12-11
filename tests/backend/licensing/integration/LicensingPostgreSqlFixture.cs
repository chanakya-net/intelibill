using System.Collections.Concurrent;
using Intelibill.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Intelibill.Licensing.Integration.Tests;

public partial class LicensingPostgreSqlFixture : IAsyncLifetime
{
    internal const string LicensingDatabase = "licensing";
    internal const string MerchantDatabase = "merchant";
    internal const string RuntimeRole = "licensing_runtime";
    internal const string MigratorRole = "licensing_migrator";
    internal const string MerchantRole = "merchant_runtime";
    private const string LicensingTemplate = "licensing_template";
    private const string MerchantTemplate = "merchant_template";
    private const string Password = "integration;fixture=password";

    // Testcontainers reaps the shared server when the test process exits.
    private static readonly PostgreSqlContainer SharedContainer = BuildContainer(logDdl: false);
    private static readonly Lazy<Task> StartShared = new(() => StartAsync(SharedContainer));
    private static readonly Lazy<Task> SharedTemplate = new(() => PrepareLicensingTemplateAsync(SharedContainer));
    // Replaying the merchant migration chain costs seconds; each execution slot clones this database once.
    private static readonly Lazy<Task> SharedMerchantTemplate = new(() => PrepareMerchantTemplateAsync(SharedContainer));
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> MasterTemplateLocks = new(StringComparer.Ordinal);

    private static PostgreSqlContainer BuildContainer(bool logDdl)
    {
        string[] command = logDdl
            ?
            [
                "-c", "log_statement=ddl", "-c", "log_line_prefix=%u@%d ",
                "-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off", "-c", "max_connections=500",
            ]
            :
            [
                "-c", "log_line_prefix=%u@%d ",
                "-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off", "-c", "max_connections=500",
            ];
        return new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("bootstrap")
            .WithUsername("bootstrap")
            .WithPassword(Password)
            .WithEnvironment("POSTGRES_HOST_AUTH_METHOD", "trust")
            .WithTmpfsMount("/var/lib/postgresql/data")
            .WithCommand(command)
            .Build();
    }

    private readonly PostgreSqlContainer _container;
    private readonly Lazy<Task> _licensingTemplate;
    private readonly Lazy<Task> _isolatedMerchantPrepared;
    private readonly bool _isolated;
    private readonly ConcurrentDictionary<string, byte> _databases = new(StringComparer.Ordinal);

    internal bool IsIsolated => _isolated;

    public LicensingPostgreSqlFixture() : this(isolated: false)
    {
    }

    protected LicensingPostgreSqlFixture(bool isolated)
    {
        _isolated = isolated;
        _container = isolated ? BuildContainer(logDdl: true) : SharedContainer;
        _licensingTemplate = isolated ? new(() => PrepareLicensingTemplateAsync(_container)) : SharedTemplate;
        _isolatedMerchantPrepared = new(() => MigrateMerchantAsync(Bootstrap(MerchantDatabase)));
    }

    public async ValueTask InitializeAsync()
    {
        if (!_isolated)
        {
            await StartShared.Value;
            return;
        }

        await StartAsync(_container);
        var licensing = DatabaseName(LicensingDatabase);
        var merchant = DatabaseName(MerchantDatabase);
        await CreateEmptyLicensingDatabaseAsync(LicensingDatabase);
        await CreateDatabaseAsync(merchant, "");
        await ExecuteAsync(Bootstrap(), $"""
            REVOKE ALL ON DATABASE "{licensing}", "{merchant}" FROM PUBLIC;
            GRANT CONNECT ON DATABASE "{licensing}" TO licensing_runtime;
            GRANT CONNECT ON DATABASE "{merchant}" TO merchant_runtime;
            """);
        await ExecuteAsync(Bootstrap(LicensingDatabase), """
            REVOKE ALL ON SCHEMA public FROM PUBLIC;
            GRANT USAGE ON SCHEMA public TO licensing_runtime;
            """);
    }

    private static async Task StartAsync(PostgreSqlContainer container)
    {
        await container.StartAsync();
        await ExecuteAsync(Bootstrap(container, "bootstrap"), """
            CREATE ROLE licensing_runtime LOGIN PASSWORD 'integration;fixture=password';
            CREATE ROLE licensing_migrator LOGIN PASSWORD 'integration;fixture=password';
            CREATE ROLE merchant_runtime LOGIN PASSWORD 'integration;fixture=password';
            """);
    }

    public async ValueTask DisposeAsync()
    {
        if (_isolated)
        {
            await _container.DisposeAsync();
            return;
        }

        try
        {
            var failures = new List<NpgsqlException>();
            using var commands = new NpgsqlCommandBuilder();
            foreach (var name in _databases.Keys.ToArray())
            {
                if (!_databases.TryRemove(name, out _))
                {
                    continue;
                }

                ClearLicensingPools(name);
                var identifier = commands.QuoteIdentifier(name);
                try
                {
                    await ExecuteAsync(Bootstrap(), $"DROP DATABASE IF EXISTS {identifier} WITH (FORCE)");
                }
                catch (NpgsqlException exception)
                {
                    failures.Add(exception);
                }
            }

            if (failures.Count > 0)
            {
                throw new AggregateException("Could not clean up all licensing test databases.", failures);
            }
        }
        finally
        {
            GC.SuppressFinalize(this);
        }
    }

    internal ValueTask<LicensingSlotLease> AcquireSlotAsync() =>
        _isolated ? ValueTask.FromResult(LicensingSlotLease.Isolated) : LicensingSlotPool.Shared.AcquireAsync();

    internal NpgsqlConnectionStringBuilder Bootstrap(string? database = null, LicensingSlotLease? slot = null) =>
        Bootstrap(_container, DatabaseName(database ?? "bootstrap", slot));

    private string DatabaseName(string name, LicensingSlotLease? slot = null)
    {
        if (_isolated)
        {
            return name;
        }

        if (name == MerchantDatabase)
        {
            if (slot?.NestedMerchantDatabaseName is { } nestedMerchant)
            {
                return nestedMerchant;
            }

            return slot is { Slot: { } executionSlot }
                ? executionSlot.MerchantDatabaseName
                : throw new InvalidOperationException(
                    "Accessing the merchant database on the shared fixture requires an active LicensingSlotLease.");
        }
        if (name == LicensingDatabase)
        {
            throw new InvalidOperationException(
                "The shared fixture does not create a class-wide licensing database; " +
                "use a per-test database or IsolatedLicensingPostgreSqlFixture.");
        }
        return name;
    }

    private static NpgsqlConnectionStringBuilder Bootstrap(PostgreSqlContainer container, string database) =>
        new()
        {
            Host = container.Hostname,
            Port = container.GetMappedPublicPort(5432),
            Database = database,
            Username = "bootstrap",
            Password = Password,
            Pooling = false,
        };

    internal NpgsqlConnectionStringBuilder Login(string database, string role, LicensingSlotLease? slot = null) =>
        new(Bootstrap(database, slot).ConnectionString) { Username = role, Password = Password };

    internal async Task CreateMigratedLicensingDatabaseAsync(string name, LicensingSlotLease? slot = null)
    {
        await _licensingTemplate.Value;
        await CloneFromTemplateWithSlotAsync(name, LicensingTemplate, slot);
    }

    internal async Task DropDatabaseAsync(string name)
    {
        if (_isolated || !_databases.TryRemove(name, out _))
        {
            return;
        }

        ClearLicensingPools(name);
        using var commands = new NpgsqlCommandBuilder();
        var identifier = commands.QuoteIdentifier(name);
        await ExecuteAsync(Bootstrap(), $"DROP DATABASE IF EXISTS {identifier} WITH (FORCE)");
    }

    private void ClearLicensingPools(string name)
    {
        var runtime = Login(name, RuntimeRole);
        foreach (var maxPoolSize in LicensingClassHostPool.KnownPoolSizes)
        {
            var pooledConn = LicensingClassHostPool.BuildPooledLicensingConnectionString(runtime, maxPoolSize);
            using var probe = new NpgsqlConnection(pooledConn);
            NpgsqlConnection.ClearPool(probe);
        }
    }

    internal Task CreateEmptyLicensingDatabaseAsync(string name) =>
        CreateDatabaseAsync(DatabaseName(name), "OWNER licensing_migrator");

    private async Task<string> CreateDatabaseAsync(string name, string options)
    {
        using var commands = new NpgsqlCommandBuilder();
        var identifier = commands.QuoteIdentifier(name);
        await ExecuteAsync(Bootstrap(), $"CREATE DATABASE {identifier} {options}");
        _databases.TryAdd(name, 0);
        return identifier;
    }

    private static async Task PrepareLicensingTemplateAsync(PostgreSqlContainer container)
    {
        var admin = Bootstrap(container, "bootstrap");
        await ExecuteAsync(admin, $"CREATE DATABASE {LicensingTemplate} OWNER licensing_migrator");
        await ExecuteAsync(admin, $"REVOKE ALL ON DATABASE {LicensingTemplate} FROM PUBLIC");
        var template = Bootstrap(container, LicensingTemplate);
        template.Username = MigratorRole;
        var options = new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(template.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        // Fixture connections are unpooled. Disposing the context leaves no session attached to the template.
        await using (var context = new LicensingDbContext(options))
        {
            await context.Database.MigrateAsync();
        }

        await ExecuteAsync(admin, $"ALTER DATABASE {LicensingTemplate} WITH ALLOW_CONNECTIONS false IS_TEMPLATE true");
    }

    private static async Task PrepareMerchantTemplateAsync(PostgreSqlContainer container)
    {
        var admin = Bootstrap(container, "bootstrap");
        await ExecuteAsync(admin, $"CREATE DATABASE {MerchantTemplate}");
        await ExecuteAsync(admin, $"REVOKE ALL ON DATABASE {MerchantTemplate} FROM PUBLIC");
        // Fixture connections are unpooled, so no session stays attached to the template.
        await MigrateMerchantAsync(Bootstrap(container, MerchantTemplate));
        await ExecuteAsync(admin, $"ALTER DATABASE {MerchantTemplate} WITH ALLOW_CONNECTIONS false IS_TEMPLATE true");
    }

    /// <summary>
    /// Brings the slot's merchant database (or isolated container's merchant database) to the current schema and
    /// runtime grants. Shared slots lazily clone the migrated template once per slot and reuse it across tests.
    /// </summary>
    internal async Task PrepareMerchantAsync(LicensingSlotLease slot)
    {
        if (_isolated)
        {
            await _isolatedMerchantPrepared.Value;
            return;
        }

        if (slot.NestedMerchantDatabaseName is { } nestedMerchant)
        {
            if (!_databases.ContainsKey(nestedMerchant))
            {
                await SharedMerchantTemplate.Value;
                await CloneFromTemplateWithSlotAsync(nestedMerchant, MerchantTemplate, slot);
                await ExecuteAsync(Bootstrap(), $"""
                    REVOKE ALL ON DATABASE "{nestedMerchant}" FROM PUBLIC;
                    GRANT CONNECT ON DATABASE "{nestedMerchant}" TO merchant_runtime;
                    """);
            }
            return;
        }

        await slot.RequireSharedSlot().EnsureMerchantDatabaseAsync(CreateSlotMerchantDatabaseAsync);
        await RetireStaleMerchantQueuesAsync(slot);
    }

    private Task RetireStaleMerchantQueuesAsync(LicensingSlotLease slot) =>
        ExecuteAsync(Bootstrap(MerchantDatabase, slot), """
            BEGIN;
            TRUNCATE public.rate_limit_buckets;
            UPDATE public.entitlement_outbox
            SET status = 'DeadLetter', lease_token = NULL, lease_expires_at = NULL
            WHERE status IN ('Pending', 'Leased', 'AwaitingAcknowledgement');
            UPDATE public.shop_registration_outbox
            SET state = 'NeedsReview', lease = NULL
            WHERE state = 'Pending';
            ALTER TABLE public.shop_affiliation_delivery_receipts DISABLE TRIGGER retain_rows;
            UPDATE public.shop_affiliation_delivery_receipts
            SET status = 'NeedsReview'
            WHERE status <> 'NeedsReview';
            ALTER TABLE public.shop_affiliation_delivery_receipts ENABLE TRIGGER retain_rows;
            INSERT INTO public.shop_affiliation_delivery_receipts (event_id, shop_id, status)
            SELECT e.id, e.shop_id, 'NeedsReview'
            FROM public.shop_affiliation_consent_events e
            WHERE e.kind = 'Accepted'
              AND NOT EXISTS (SELECT FROM public.shop_affiliation_delivery_receipts r WHERE r.event_id = e.id)
            ON CONFLICT DO NOTHING;
            INSERT INTO public.shop_trial_receipts (event_id, shop_id, status, reason)
            SELECT c.event_id, c.shop_id, 'NeedsReview', 'fixture-reset'
            FROM public.shop_trial_consents c
            WHERE NOT EXISTS (SELECT FROM public.shop_trial_receipts r WHERE r.event_id = c.event_id)
            ON CONFLICT DO NOTHING;
            COMMIT;
            """);

    private static async Task CreateSlotMerchantDatabaseAsync(string slotMerchantName)
    {
        await SharedMerchantTemplate.Value;
        await WithMasterTemplateLockAsync(MerchantTemplate, async () =>
        {
            var admin = Bootstrap(SharedContainer, "bootstrap");
            await ExecuteAsync(admin, $"CREATE DATABASE {slotMerchantName} TEMPLATE {MerchantTemplate}");
            await ExecuteAsync(admin, $"""
                REVOKE ALL ON DATABASE "{slotMerchantName}" FROM PUBLIC;
                GRANT CONNECT ON DATABASE "{slotMerchantName}" TO merchant_runtime;
                """);
        });
    }

    private static async Task WithMasterTemplateLockAsync(string masterTemplate, Func<Task> action)
    {
        var gate = MasterTemplateLocks.GetOrAdd(masterTemplate, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            await action();
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task MigrateMerchantAsync(NpgsqlConnectionStringBuilder owner)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(owner.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var context = new ApplicationDbContext(options))
        {
            await context.Database.MigrateAsync();
        }

        await ExecuteAsync(owner, """
            REVOKE ALL ON SCHEMA public FROM PUBLIC;
            GRANT USAGE ON SCHEMA public TO merchant_runtime;
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO merchant_runtime;
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO merchant_runtime;
            GRANT EXECUTE ON FUNCTION public.claim_entitlement_delivery(timestamptz,uuid) TO merchant_runtime;
            GRANT EXECUTE ON FUNCTION public.finish_entitlement_delivery(uuid,uuid,timestamptz,boolean,boolean,text) TO merchant_runtime;
            GRANT EXECUTE ON FUNCTION public.due_merchant_entitlement_reconciliation(timestamptz) TO merchant_runtime;
            DO $$ BEGIN
                IF to_regclass('public.audit_outbox') IS NOT NULL THEN
                    REVOKE UPDATE ON public.audit_outbox FROM merchant_runtime;
                END IF;
                IF to_regclass('public.identity_audit_outbox') IS NOT NULL THEN
                    REVOKE UPDATE ON public.identity_audit_outbox FROM merchant_runtime;
                END IF;
                IF to_regprocedure('public.pending_shop_enforcement_activations()') IS NOT NULL THEN
                    GRANT EXECUTE ON FUNCTION public.pending_shop_enforcement_activations() TO merchant_runtime;
                END IF;
                IF to_regprocedure('public.claimable_export_job_shops(timestamptz,uuid)') IS NOT NULL THEN
                    GRANT EXECUTE ON FUNCTION public.claimable_export_job_shops(timestamptz,uuid) TO merchant_runtime;
                END IF;
                IF to_regprocedure('public.claimable_gst_catalogue_scan_shops(timestamptz,uuid)') IS NOT NULL THEN
                    GRANT EXECUTE ON FUNCTION public.claimable_gst_catalogue_scan_shops(timestamptz,uuid) TO merchant_runtime;
                END IF;
                IF to_regprocedure('public.expired_export_job_shops(timestamptz,uuid)') IS NOT NULL THEN
                    GRANT EXECUTE ON FUNCTION public.expired_export_job_shops(timestamptz,uuid) TO merchant_runtime;
                END IF;
                IF to_regprocedure('public.audit_outbox_pending_shops(uuid)') IS NOT NULL THEN
                    GRANT EXECUTE ON FUNCTION public.audit_outbox_pending_shops(uuid) TO merchant_runtime;
                END IF;
            END $$;
            """);
    }

    internal async Task SetConnectionsAsync(string database, bool allowed, LicensingSlotLease? slot = null)
    {
        database = DatabaseName(database, slot);
        Assert.True(_databases.ContainsKey(database),
            "Only databases created by this Testcontainers fixture can be paused.");
        await ExecuteAsync(Bootstrap(), $"""ALTER DATABASE "{database}" ALLOW_CONNECTIONS {allowed}""");
        if (!allowed)
        {
            await ExecuteAsync(Bootstrap(), $"""
                SELECT pg_terminate_backend(pid, 5000) FROM pg_stat_activity WHERE datname = '{database}';
                """);
        }
    }

    internal async Task<string[]> ReadRuntimeDdlAsync()
    {
        var (_, stderr) = await _container.GetLogsAsync();
        var lines = stderr.Split('\n');
        Assert.Contains(lines, line => line.Contains("licensing_migrator@licensing LOG:", StringComparison.Ordinal)
            && line.Contains("CREATE TABLE public.licensing_probe", StringComparison.Ordinal));
        return lines.Where(line => line.Contains("licensing_runtime@licensing LOG:", StringComparison.Ordinal)
            && (line.Contains("statement:", StringComparison.Ordinal) || line.Contains("execute ", StringComparison.Ordinal))).ToArray();
    }

    internal Task ChangeRuntimeRoleAsync(string sql) => ExecuteAsync(Bootstrap(LicensingDatabase), sql);

    internal Task CreateProbeTableAsync() => ExecuteAsync(Login(LicensingDatabase, MigratorRole), """
        CREATE TABLE public.licensing_probe (value integer NOT NULL);
        INSERT INTO public.licensing_probe VALUES (42);
        GRANT SELECT, INSERT ON public.licensing_probe TO licensing_runtime;
        """);

    internal Task DropProbeTableAsync() => ExecuteAsync(
        Login(LicensingDatabase, MigratorRole), "DROP TABLE public.licensing_probe");

    internal async Task<CatalogSnapshot> ReadLicensingCatalogAsync()
    {
        await using var connection = new NpgsqlConnection(Bootstrap(LicensingDatabase).ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT coalesce(string_agg(nspname, ',' ORDER BY nspname), '')
            FROM pg_namespace WHERE nspname !~ '^pg_' AND nspname <> 'information_schema';
            SELECT coalesce(string_agg(n.nspname || '.' || c.relname, ',' ORDER BY n.nspname, c.relname), '')
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema';
            """, connection);
        string schemas;
        string tables;
        await using (var reader = await command.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            schemas = reader.GetString(0);
            await reader.NextResultAsync();
            await reader.ReadAsync();
            tables = reader.GetString(0);
        }
        command.CommandText = "SELECT value FROM public.licensing_probe ORDER BY value LIMIT 1";
        var value = tables.Contains("public.licensing_probe", StringComparison.Ordinal)
            ? (int?)await command.ExecuteScalarAsync()
            : null;
        return new CatalogSnapshot(schemas, tables, value);
    }

    internal sealed record CatalogSnapshot(string Schemas, string Tables, int? ProbeValue);

    internal static async Task<object?> ReadScalarAsync(NpgsqlConnectionStringBuilder settings, string sql)
    {
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    internal static async Task ExecuteAsync(NpgsqlConnectionStringBuilder settings, string sql)
    {
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

// Cluster-level privilege tests run serially. Migration tests already hold their outer fixture's slot.
public sealed class IsolatedLicensingPostgreSqlFixture() : LicensingPostgreSqlFixture(isolated: true)
{
    internal Task PrepareMerchantAsync() => PrepareMerchantAsync(LicensingSlotLease.Isolated);
}
