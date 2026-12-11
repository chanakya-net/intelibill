using Intelibill.Infrastructure.Options;
using Npgsql;

namespace Intelibill.Integration.Tests;

/// <summary>
/// The deployed role split, reproduced in the test container: migrations and
/// test inspection run as the owner, API requests run as a login role that
/// holds DML and nothing else. Without this the integration suite collects its
/// evidence as a superuser, which bypasses row-level security outright and
/// makes a green run say nothing about tenant isolation.
/// </summary>
/// <remarks>
/// Mirrors <c>scripts/db/bootstrap-environment-databases.sql</c>: USAGE on the schema without
/// CREATE, no ownership, no BYPASSRLS. The role is a cluster object, shared by
/// every test database; the privileges are database objects, granted once on the
/// migrated template and inherited by each copy of it.
/// </remarks>
internal static class RestrictedRuntimeRole
{
    public const string Name = "intelibill_app";

    public const string Password = "intelibill_app_password";

    public static string ConnectionStringFor(string migratorConnectionString, int? maxPoolSize = null)
    {
        var builder = new NpgsqlConnectionStringBuilder(migratorConnectionString)
        {
            Username = Name,
            Password = Password,
            MaxAutoPrepare = DatabaseOptions.DefaultMaxAutoPrepare,
        };

        if (maxPoolSize is not null)
        {
            builder.MaxPoolSize = maxPoolSize.Value;
        }

        return builder.ConnectionString;
    }

    /// <summary>
    /// Creates the login role, or re-asserts its attributes if a previous run
    /// left it behind. Attributes are restated rather than assumed: a role that
    /// kept BYPASSRLS from an earlier experiment would silently disarm every
    /// isolation assertion in the suite.
    /// </summary>
    public static async Task EnsureAsync(string migratorConnectionString)
    {
        await using var connection = new NpgsqlConnection(migratorConnectionString);
        await connection.OpenAsync();

        // One transaction, one caller at a time: classes run side by side, and two
        // sessions restating the same role would fail with a concurrent-update error.
        await ExecuteAsync(connection, $"""
            select pg_advisory_xact_lock(7403115);
            do $$
            begin
                if not exists (select 1 from pg_roles where rolname = '{Name}') then
                    create role {Name} login password '{Password}';
                end if;
            end
            $$;
            alter role {Name} with login password '{Password}'
                nosuperuser nocreatedb nocreaterole nobypassrls noinherit;
            """);
    }

    /// <summary>
    /// Grants the runtime role exactly what the application needs: schema
    /// USAGE, table DML, sequence usage, and the export workers' due-shop
    /// lookups, which hosted services call in every test host. Called once the
    /// schema exists: on the template, and by tests that migrate a database of their own.
    /// </summary>
    public static async Task GrantAsync(string migratorConnectionString)
    {
        await using var connection = new NpgsqlConnection(migratorConnectionString);
        await connection.OpenAsync();

        await ExecuteAsync(connection, $"""
            revoke create on schema public from public;
            revoke create on schema public from {Name};
            grant usage on schema public to {Name};
            grant select, insert, update, delete on all tables in schema public to {Name};
            grant usage, select on all sequences in schema public to {Name};
            alter default privileges in schema public
                grant select, insert, update, delete on tables to {Name};
            alter default privileges in schema public
                grant usage, select on sequences to {Name};
            do $$ begin
                if to_regclass('public.audit_outbox') is not null then
                    revoke update on public.audit_outbox from {Name};
                end if;
                if to_regclass('public.identity_audit_outbox') is not null then
                    revoke update on public.identity_audit_outbox from {Name};
                end if;
                if to_regprocedure('public.claimable_export_job_shops(timestamptz,uuid)') is not null then
                    grant execute on function public.claimable_export_job_shops(timestamptz,uuid) to {Name};
                end if;
                if to_regprocedure('public.claimable_gst_catalogue_scan_shops(timestamptz,uuid)') is not null then
                    grant execute on function public.claimable_gst_catalogue_scan_shops(timestamptz,uuid) to {Name};
                end if;
                if to_regprocedure('public.expired_export_job_shops(timestamptz,uuid)') is not null then
                    grant execute on function public.expired_export_job_shops(timestamptz,uuid) to {Name};
                end if;
                if to_regprocedure('public.audit_outbox_pending_shops(uuid)') is not null then
                    grant execute on function public.audit_outbox_pending_shops(uuid) to {Name};
                end if;
            end $$;
            """);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
