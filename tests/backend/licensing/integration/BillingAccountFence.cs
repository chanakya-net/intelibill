using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// An open owner transaction holding the billing account fence (<c>'b' || account_id</c>) until disposed, so
/// competing provider writes queue behind it and then run one after the other.
/// </summary>
internal sealed class BillingAccountFence(NpgsqlConnectionStringBuilder owner, NpgsqlConnection connection,
    NpgsqlTransaction transaction, int pid) : IAsyncDisposable
{
    internal static async Task<BillingAccountFence> HoldAsync(AccessStatusFixture.Hosts hosts, Guid account)
    {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var connection = new NpgsqlConnection(hosts.LicensingOwner.ConnectionString);
#pragma warning restore CA2000
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var take = new NpgsqlCommand("""
            SELECT pg_advisory_xact_lock(hashtextextended('b' || $1::text, 0)), pg_backend_pid()
            """, connection, transaction);
        take.Parameters.AddWithValue(account);
        await using var reader = await take.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return new(hosts.LicensingOwner, connection, transaction, reader.GetInt32(1));
    }

    /// <summary>Waits until at least <paramref name="expected"/> other backends are blocked by this fence.</summary>
    internal async Task<long> WaitForBlockedAsync(long expected)
    {
        var blocked = 0L;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            blocked = (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(owner,
                $"SELECT count(*) FROM pg_stat_activity WHERE {pid} = ANY(pg_blocking_pids(pid))"))!;
            if (blocked >= expected)
            {
                return blocked;
            }

            await Task.Delay(20);
        }
        return blocked;
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.RollbackAsync();
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }
}
