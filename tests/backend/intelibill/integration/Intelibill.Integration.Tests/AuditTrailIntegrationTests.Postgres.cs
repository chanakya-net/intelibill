using Intelibill.Infrastructure.Repositories;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class AuditTrailIntegrationTests
{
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
}
