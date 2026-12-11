using System.Net;
using System.Net.Http.Json;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CoverageExceptionTests
{
    /// <summary>
    /// The consume receipt hands the paid slot over only once it holds the billing-account lock and both shops'
    /// coverage locks. A fence holding the incoming shop's lock pauses it there; a competing slot assignment for the
    /// same shop waits behind the account lock, and after release exactly one of them covers the shop.
    /// </summary>
    [Fact]
    public async Task ConsumeReceiptHandsOffUnderBothShopLocksAndACompetingSlotRequestLoses()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var f = await StartPermitFixtureAsync(database, key, January31);
        var (p, term) = await PrepareWithTradingNorthAsync(f);
        var permit = await IssueRealPermitAsync(f, p.Shops[2], EarlyStart, deliverObservation: true);
        var id = await CreateConsentedExceptionAsync(f, p, term, EarlyStart, permit.ValidUntil, "Wait", permit.ValidUntil);
        var (manager, _) = await f.Checkout.Trial.Catalogue.ManagerAsync("handoff.lock.manager@example.test");
        using var _ = manager;
        var preview = await AdminPreviewAsync(manager, p.Account, id);
        using (var approved = await AdminApproveAsync(manager, p.Account, id, Guid.NewGuid(), preview, "Fenced handoff"))
        {
            Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        }
        // Prepare, its receipt, then Consume; the merchant's consume receipt is the next licensing delivery.
        await DrainAtAsync(f, EarlyStart, licensing: true);
        await DrainAtAsync(f, EarlyStart, licensing: false);
        await DrainAtAsync(f, EarlyStart, licensing: true);
        Assert.Equal(1L, await f.CountAsync("coverage_replacement_exception_approvals", $"exception_id='{id}' AND state='Consuming'"));

        var incoming = p.Shops[3].ShopId;
        await using var fence = await IncomingShopFenceAsync(f, incoming);
        // Deliver without moving the session clock, so the competing merchant session stays valid meanwhile.
        f.Checkout.Delivery.Transport.LeaseClock.Now = EarlyStart.AddSeconds(1);
        var receipt = f.Checkout.Delivery.DrainAsync(false);
        await WaitBehindFenceAsync(f, fence.Pid, 1, receipt);
        Assert.Equal(0L, await f.CountAsync("paid_slot_handoffs", $"exception_id='{id}'"));
        var competing = p.Payer.Client.PostAsJsonAsync(
            SlotAssignmentTests.Slots(p, term),
            SlotAssignmentTests.Request(incoming, Guid.NewGuid()));
        await WaitBehindFenceAsync(f, fence.Pid, 2, competing);
        await fence.ReleaseAsync();

        await receipt;
        using var slot = await competing;
        Assert.False(slot.IsSuccessStatusCode);
        Assert.Equal(1L, await f.CountAsync("paid_slot_handoffs", $"exception_id='{id}' AND incoming_shop_id='{incoming}'"));
        Assert.Equal(1L, await f.CountAsync("coverage_replacement_exception_approvals", $"exception_id='{id}' AND state='Applied'"));
        Assert.Equal(0L, await f.CountAsync("coverage_slot_assignments", $"shop_id='{incoming}'"));
    }

    private static async Task<SimulatorPurchaseTests.TableFence> IncomingShopFenceAsync(SubscriptionRenewalFixture f, Guid shop)
    {
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        var connection = new NpgsqlConnection(f.Hosts.LicensingOwner.ConnectionString);
#pragma warning restore CA2000
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended('g' || $1::text, 0))", connection, transaction);
        command.Parameters.AddWithValue(shop.ToString("D"));
        await command.ExecuteNonQueryAsync();
        return new(connection, transaction);
    }

    /// <summary>Waits until <paramref name="expected"/> sessions queue behind the fence, failing if the request finished first.</summary>
    private static async Task WaitBehindFenceAsync(SubscriptionRenewalFixture f, int fence, int expected, Task request)
    {
        await using var observer = new NpgsqlConnection(f.Hosts.LicensingOwner.ConnectionString);
        await observer.OpenAsync();
        await using var count = new NpgsqlCommand("""
            WITH RECURSIVE blocked(pid) AS (
                SELECT pid FROM pg_stat_activity WHERE datname = current_database() AND $1 = ANY(pg_blocking_pids(pid))
                UNION
                SELECT a.pid FROM pg_stat_activity a JOIN blocked b ON b.pid = ANY(pg_blocking_pids(a.pid))
                WHERE a.datname = current_database())
            SELECT count(*)::int FROM blocked
            """, observer);
        count.Parameters.AddWithValue(fence);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while ((int)(await count.ExecuteScalarAsync(timeout.Token))! < expected)
        {
            if (request is Task<HttpResponseMessage> { IsCompleted: true } done)
            {
                using var response = await done;
                Assert.Fail($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            }
            Assert.False(request.IsCompleted, "The request finished without waiting behind the shop coverage lock.");
            await Task.Delay(15, timeout.Token);
        }
    }
}
