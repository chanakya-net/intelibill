using System.Diagnostics;
using System.Net;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessAttentionTests
{
    private const string ConcurrentReader = "attention-concurrent-manager@example.test";

    [Fact]
    public async Task AuthorizedReadsShareSessionFenceWithOtherReaders()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        using var platform = await AccessTimelineTests.SignInPlatformAsync(fixture.Checkout.Delivery);
        using var manager = await AccessTimelineTests.SignInRoleAsync(
            fixture.Checkout.Delivery, platform, "licensing-manager", ConcurrentReader);
        using var second = manager.Fork(AuditHistoryTests.RawClient(fixture.Checkout.Delivery.Trial.Catalogue.Api));
        var owner = fixture.Hosts.LicensingOwner;
        var sessionId = await ConcurrentSessionAsync(owner);
        await using var gate = new NpgsqlConnection(owner.ConnectionString);
        await gate.OpenAsync();
        await using var barrier = await gate.BeginTransactionAsync();
        await AccessStatusTests.HoldRowAsync(barrier, "SELECT id FROM admin_sessions WHERE id = $1 FOR SHARE", sessionId);

        var responses = await Task.WhenAll(manager.SendAsync(HttpMethod.Get, Route), second.SendAsync(HttpMethod.Get, Route));
        foreach (var response in responses)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }
    }

    [Fact]
    public async Task LiveReadHoldsSessionFenceUntilRevocationCanCommit()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        using var platform = await AccessTimelineTests.SignInPlatformAsync(fixture.Checkout.Delivery);
        using var manager = await AccessTimelineTests.SignInRoleAsync(
            fixture.Checkout.Delivery, platform, "licensing-manager", ConcurrentReader);
        var owner = fixture.Hosts.LicensingOwner;
        var sessionId = await ConcurrentSessionAsync(owner);

        await using var gate = new NpgsqlConnection(owner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(owner.ConnectionString);
        await monitor.OpenAsync();
        await using var barrier = await gate.BeginTransactionAsync();
        await using (var blockFacts = new NpgsqlCommand("LOCK TABLE public.complimentary_grants IN ACCESS EXCLUSIVE MODE", gate, barrier))
        {
            await blockFacts.ExecuteNonQueryAsync();
        }

        var read = manager.SendAsync(HttpMethod.Get, Route);
        await AccessStatusTests.WaitForStatusLocksAsync(monitor, "%access_attention_facts%", read);
        await using var writer = new NpgsqlConnection(owner.ConnectionString);
        await writer.OpenAsync();
        await using var revoke = new NpgsqlCommand("UPDATE public.admin_sessions SET revoked_at = created_at WHERE id = $1", writer);
        revoke.Parameters.AddWithValue(sessionId);
        var revocation = revoke.ExecuteNonQueryAsync();
        await WaitForRevocationLockAsync(monitor, writer.ProcessID, revocation);
        await barrier.CommitAsync();

        using var before = await read;
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(1, await revocation);
        using var after = await manager.SendAsync(HttpMethod.Get, Route);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    private static async Task WaitForRevocationLockAsync(NpgsqlConnection monitor, int writerPid, Task write)
    {
        await using var sql = new NpgsqlCommand("SELECT cardinality(pg_blocking_pids($1)) > 0", monitor);
        sql.Parameters.AddWithValue(writerPid);
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(5))
        {
            if (await sql.ExecuteScalarAsync() is true)
            {
                return;
            }

            Assert.False(write.IsCompleted, "Session revocation committed before the read completed.");
            await Task.Delay(10);
        }
        Assert.Fail("Expected session revocation to wait for the live read's fence.");
    }

    private static async Task<Guid> ConcurrentSessionAsync(NpgsqlConnectionStringBuilder owner) =>
        (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(owner, $"""
            SELECT s.id FROM public.admin_sessions s JOIN public.admin_identities a ON a.id = s.admin_id
            WHERE a.email = '{ConcurrentReader.ToUpperInvariant()}' AND s.revoked_at IS NULL
            """))!;
}
