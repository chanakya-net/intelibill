using System.Net;
using System.Net.Http.Json;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The fulfilment writer takes each shop's coverage lock (<c>'g' || shop_id</c>) after the billing-account lock and
/// decides the shop's paid coverage only once it holds it. A fence holding that shop lock pauses the first payment
/// after it took the account lock, so the competing payment provably waits behind it.
/// </summary>
public sealed partial class SimulatorPurchaseTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PaymentsRacingForOneShopWaitOnItsCoverageLockAndCoverItOnce(bool onlineFirst)
    {
        await using var fixture = await SimulatorPurchaseFixture.StartAsync(database, new BillingDelegationClock { Now = WholeSecondStart },
            ManualPaymentTests.Settings);
        var (payer, _, shops, quote) = await fixture.AcceptedQuoteAsync(1);
        var attempt = (await StartAsync(payer.Client, quote, HttpStatusCode.Created)).GetProperty("attemptId").GetGuid();
        await CaptureAsync(payer.Client, quote, attempt);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture);
        Task<HttpResponseMessage> Online() =>
            payer.Client.PostAsJsonAsync(VerifyPath(quote, attempt), new { launcherOutcome = (string?)null });
        Task<HttpResponseMessage> Manual() =>
            ComplimentaryGrantFixture.PostAsync(
                billing,
                ManualPaymentTests.Path(quote),
                ManualPaymentTests.Receipt(quote, WholeSecondStart));

        await using var fence = await ShopLockFenceAsync(fixture, shops[0].ShopId);
        var first = onlineFirst ? Online() : Manual();
        await WaitForBlockedChainAsync(fixture, fence.Pid, 1);
        Assert.Equal(0L, await fixture.CountAsync("payment_fulfilments"));
        var second = onlineFirst ? Manual() : Online();
        await WaitForBlockedChainAsync(fixture, fence.Pid, 2);
        await fence.ReleaseAsync();

        using var online = await (onlineFirst ? first : second);
        using var manual = await (onlineFirst ? second : first);
        Assert.Equal(HttpStatusCode.OK, online.StatusCode);
        Assert.Equal(HttpStatusCode.Created, manual.StatusCode);
        var body = await CatalogueAdminFixture.BodyAsync(manual);
        Assert.Equal(onlineFirst ? "NeedsReview" : "Fulfilled", body.GetProperty("fulfilment").GetString());
        await AssertSingleFulfilmentAsync(fixture, quote, 1);
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilment_shops", $"shop_id = '{shops[0].ShopId:D}'"));
        Assert.Equal(1L, await fixture.CountAsync("paid_fresh_starts", $"order_id = '{quote.OrderId:D}'"));
    }

    private static async Task<TableFence> ShopLockFenceAsync(SimulatorPurchaseFixture fixture, Guid shop)
    {
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        var connection = new NpgsqlConnection(fixture.Hosts.LicensingOwner.ConnectionString);
#pragma warning restore CA2000
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended('g' || $1::text, 0))", connection, transaction);
        command.Parameters.AddWithValue(shop.ToString("D"));
        await command.ExecuteNonQueryAsync();
        return new(connection, transaction);
    }
}
