using System.Security.Cryptography;
using System.Text;
using Intelibill.Infrastructure.Data;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class SignedServicePolicyManifestTests(PostgreSqlTestFixture fixture)
{
    [Fact]
    public async Task EverySignedChannelTableForcesExactlyItsExistingPolicies()
    {
        await using var lease = await fixture.AcquireDatabaseAsync();
        var policies = SignedServicePolicyManifest.Policies;
        var tables = TenantPolicyManifest.SignedServiceTables.Select(entry => entry.Table).Order().ToArray();
        Assert.Equal(tables, policies.Select(policy => policy.Table).Distinct().Order().ToArray());
        Assert.Empty(TenantPolicyManifest.ExemptTables.Select(entry => entry.Table).Intersect(tables));
        var actual = await ReadPoliciesAsync(lease.MigratorConnectionString, tables);
        Assert.Equal(policies.OrderBy(policy => (policy.Table, policy.Name)),
            actual.OrderBy(policy => (policy.Table, policy.Name)));
    }

    // Raw SQL reason: RLS contract verification must read PostgreSQL's actual policy predicates, grants and FORCE flags.
    private static async Task<List<SignedServicePolicyDefinition>> ReadPoliciesAsync(string connectionString, string[] tables)
    {
        const string sql = """
            SELECT t.relname, p.polname, pg_get_expr(p.polqual, p.polrelid), pg_get_expr(p.polwithcheck, p.polrelid),
                p.polcmd::text, p.polpermissive,
                (SELECT string_agg(CASE WHEN r = 0 THEN 'PUBLIC' WHEN r = t.relowner THEN '<table-owner>' ELSE
                    pg_get_userbyid(r) END, ',' ORDER BY r)
                    FROM unnest(p.polroles) r), t.relrowsecurity, t.relforcerowsecurity
            FROM pg_class t
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_policy p ON p.polrelid = t.oid
            WHERE n.nspname = 'public' AND t.relname = ANY(@tables)
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("tables", tables);
        await using var reader = await command.ExecuteReaderAsync();
        var policies = new List<SignedServicePolicyDefinition>();
        while (await reader.ReadAsync())
        {
            Assert.True(reader.GetBoolean(7), $"{reader.GetString(0)} must enable RLS");
            Assert.True(reader.GetBoolean(8), $"{reader.GetString(0)} must force RLS");
            policies.Add(new SignedServicePolicyDefinition(reader.GetString(0), reader.GetString(1),
                Fingerprint(reader, 2), Fingerprint(reader, 3), reader.GetString(4)[0],
                reader.GetBoolean(5), reader.GetString(6)));
        }

        return policies;
    }

    private static string? Fingerprint(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal)
        ? null
        : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reader.GetString(ordinal))));
}
