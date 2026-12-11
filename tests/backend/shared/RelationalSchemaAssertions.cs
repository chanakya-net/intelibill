using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Intelibill.Tests.Integration;

internal static class RelationalSchemaAssertions
{
    internal static async Task MatchPostgreSqlCatalogAsync(DbContext db, string connectionString)
    {
        var catalog = await ReadColumnsAsync(connectionString);
        var failures = new List<string>();
        var model = db.Model.GetRelationalModel();
        var tables = model.Tables.Cast<Microsoft.EntityFrameworkCore.Metadata.ITableBase>()
            .Concat(model.Views).ToArray();
        Assert.NotEmpty(tables);
        foreach (var table in tables)
        {
            foreach (var column in table.Columns)
            {
                var key = (table.Schema ?? "public", table.Name, column.Name);
                if (!catalog.TryGetValue(key, out var actual))
                {
                    failures.Add($"Missing {key}");
                    continue;
                }

                if (Normalize(column.StoreType) != Normalize(actual.Type))
                {
                    failures.Add($"{key}: model type {column.StoreType}, catalog type {actual.Type}");
                }

                if (column.IsNullable != actual.Nullable)
                {
                    failures.Add($"{key}: model nullable {column.IsNullable}, catalog nullable {actual.Nullable}");
                }

                if (actual.Identity is { } identity)
                {
                    var expected = identity == "ALWAYS" ? "IdentityAlwaysColumn" : "IdentityByDefaultColumn";
                    var properties = db.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties());
                    if (!properties.Any(property => property.DeclaringType is Microsoft.EntityFrameworkCore.Metadata.IEntityType entity
                        && entity.GetTableName() == table.Name
                        && property.GetColumnName() == column.Name
                        && property.FindAnnotation("Npgsql:ValueGenerationStrategy")?.Value?.ToString() == expected))
                    {
                        failures.Add($"{key}: expected {expected} generation mapping");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    // Raw SQL reason: Schema parity must inspect information_schema and system xmin metadata independently of EF's model.
    private static async Task<Dictionary<(string, string, string), Column>> ReadColumnsAsync(string connectionString)
    {
        const string sql = """
            SELECT c.table_schema, c.table_name, c.column_name, c.is_nullable = 'YES',
                pg_catalog.format_type(a.atttypid, a.atttypmod), c.identity_generation
            FROM information_schema.columns c
            JOIN pg_catalog.pg_namespace n ON n.nspname = c.table_schema
            JOIN pg_catalog.pg_class t ON t.relnamespace = n.oid AND t.relname = c.table_name
            JOIN pg_catalog.pg_attribute a ON a.attrelid = t.oid AND a.attname = c.column_name
            WHERE c.table_schema = 'public'
            UNION ALL
            SELECT n.nspname, t.relname, a.attname, NOT a.attnotnull,
                pg_catalog.format_type(a.atttypid, a.atttypmod), NULL::text
            FROM pg_catalog.pg_attribute a
            JOIN pg_catalog.pg_class t ON t.oid = a.attrelid
            JOIN pg_catalog.pg_namespace n ON n.oid = t.relnamespace
            WHERE n.nspname = 'public' AND a.attname = 'xmin' AND a.attnum < 0
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new Dictionary<(string, string, string), Column>();
        while (await reader.ReadAsync())
        {
            columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)),
                new Column(reader.GetString(4), reader.GetBoolean(3), reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return columns;
    }

    private static string Normalize(string storeType) => storeType
        .Replace("character varying", "varchar", StringComparison.Ordinal)
        .Replace("character(", "char(", StringComparison.Ordinal)
        .Replace("timestamp with time zone", "timestamptz", StringComparison.Ordinal)
        .Replace("timestamp without time zone", "timestamp", StringComparison.Ordinal)
        .Replace(" ", "", StringComparison.Ordinal);

    private sealed record Column(string Type, bool Nullable, string? Identity);
}
