using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Business logic belongs in C#, not in SQL (<c>.agents/rules/maintainability.md</c> §4). These tests compare
/// every trigger function and every other SQL function in a migrated database with the lists in
/// <c>SchemaPolicy/</c>, so a new one fails the build until someone adds its name there on purpose.
/// </summary>
public sealed class SqlLogicPolicyTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Rule = "Triggers may only refuse UPDATE, DELETE or TRUNCATE of recorded evidence, and new SQL " +
        "functions may only read (.agents/rules/maintainability.md §4). Put rules, writes, locks and state " +
        "transitions in C#; list a name only if it follows the rule.";

    private const string TriggerFunctions = """
        SELECT DISTINCT n.nspname || '.' || p.proname
        FROM pg_trigger t
        JOIN pg_proc p ON p.oid = t.tgfoid
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE NOT t.tgisinternal
        """;

    private const string OtherFunctions = """
        SELECT DISTINCT n.nspname || '.' || p.proname
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname NOT IN ('pg_catalog', 'information_schema')
            AND n.nspname NOT LIKE 'pg\_toast%'
            AND n.nspname NOT LIKE 'pg\_temp%'
            AND NOT EXISTS (
                SELECT FROM pg_depend d
                WHERE d.classid = 'pg_proc'::regclass AND d.objid = p.oid AND d.deptype = 'e')
            AND NOT EXISTS (SELECT FROM pg_trigger t WHERE t.tgfoid = p.oid AND NOT t.tgisinternal)
        """;

    [Fact]
    public Task TriggerFunctionsAreExactlyTheListedOnes() =>
        AssertListedAsync(TriggerFunctions, "trigger-functions.txt");

    [Fact]
    public Task SqlFunctionsAreExactlyTheListedOnes() =>
        AssertListedAsync(OtherFunctions, "sql-functions.txt");

    private async Task AssertListedAsync(string sql, string listFile)
    {
        var actual = await ReadNamesAsync(sql);
        var listed = await ReadListAsync(listFile);
        var added = actual.Except(listed, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var dropped = listed.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(
            added.Length == 0 && dropped.Length == 0,
            $"SchemaPolicy/{listFile} is out of date.\n" +
            $"Not listed: {string.Join(", ", added)}\n" +
            $"Listed but gone (delete the line): {string.Join(", ", dropped)}\n" +
            Rule);
    }

    private async Task<HashSet<string>> ReadNamesAsync(string sql)
    {
        var name = "sql_policy_" + Guid.NewGuid().ToString("N");
        await database.CreateMigratedLicensingDatabaseAsync(name);
        try
        {
            var migrator = database.Login(name, LicensingPostgreSqlFixture.MigratorRole);
            await using var connection = new NpgsqlConnection(migrator.ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (await reader.ReadAsync())
            {
                names.Add(reader.GetString(0));
            }

            return names;
        }
        finally
        {
            await database.DropDatabaseAsync(name);
        }
    }

    private static async Task<HashSet<string>> ReadListAsync(string listFile)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "SchemaPolicy", listFile);
        var lines = await File.ReadAllLinesAsync(path);
        return lines
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToHashSet(StringComparer.Ordinal);
    }
}
