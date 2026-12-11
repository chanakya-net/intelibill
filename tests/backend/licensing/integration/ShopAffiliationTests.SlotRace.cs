using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ShopAffiliationTests
{
    /// <summary>
    /// Two owners accept the last free slot of one term and both decisions reach licensing while the billing-account
    /// fence is held. Delivery judges the free slot only after it takes the account lock, so exactly one decision
    /// applies an affiliation and the other needs review.
    /// </summary>
    [Fact]
    public async Task DecisionsRacingForTheLastSlotApplyExactlyOne()
    {
        using var key = RSA.Create(2048);
        using var captured = new CaptureDeliveries();
        await using var host = await StartAsync(captured.Attach, key, licensingPoolSize: 4);
        using var client = host.Licensing.CreateClient();
        using var payer = host.Merchant.CreateClient();
        await SignInAsync(host, payer);
        var account = await CreateAccountAsync(payer);
        var now = host.Fixture.Clock.Now;
        var term = await SeedTermAsync(database.Bootstrap(host.Fixture.Owner.Database), account, now.AddDays(-5), now.AddDays(25));
        using var first = host.Merchant.CreateClient();
        using var second = host.Merchant.CreateClient();
        var consents = new List<(HttpClient Owner, string Path)>();
        foreach (var owner in new[] { first, second })
        {
            var shop = await SignInAsync(host, owner, withShop: true);
            var request = await RequestAsync(payer, account, shop, term);
            captured.Watch(request);
            var path = ConsentPath(account, shop, request);
            await DecideAsync(owner, path, "grant");
            Assert.Equal("Accepted", await DecideAsync(owner, path, "accept"));
            consents.Add((owner, path));
        }
        var bodies = await captured.BodiesAsync(2);

        var outcomes = await DeliverBehindFenceAsync(host, client, key, account, bodies);
        Assert.Equal(["Applied", "NeedsReview"], outcomes.Order().ToArray());
        Assert.Equal(1L, await BillingAccountsFixture.CountAsync(database, host.Fixture,
            $"SELECT count(*) FROM public.shop_affiliations WHERE term_id = '{term:D}'"));
        Assert.Equal(
            2L,
            await BillingAccountsFixture.CountAsync(database, host.Fixture, "SELECT count(*) FROM public.shop_affiliation_inbox"));

        // Each test has a different licensing database but shares the merchant fixture.
        captured.Forward();
        foreach (var (owner, path) in consents)
        {
            await WaitForMerchantReceiptAsync(owner, path);
        }
    }

    private async Task<string[]> DeliverBehindFenceAsync(Hosts host, HttpClient client, RSA key, Guid account, byte[][] bodies)
    {
        await using var db = new NpgsqlConnection(database.Bootstrap(host.Fixture.Owner.Database).ConnectionString);
        await db.OpenAsync();
        Task<HttpResponseMessage>[] deliveries;
        await using (var fence = await BillingManagerRemovalTests.HoldAccountFenceAsync(db, account))
        {
            var signedAt = host.Fixture.Clock.Now.ToUnixTimeSeconds();
            deliveries = [.. bodies.Select(body => DeliverAsync(client, body, SignDelivery(key, body, signedAt), DeliveryPath))];
            await BillingManagerRemovalTests.WaitForLockAsync(db, fence, "advisory", 2);
            await fence.CommitAsync();
        }

        var outcomes = new List<string>();
        foreach (var delivery in deliveries)
        {
            using var response = await delivery;
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            outcomes.Add((await response.Content.ReadFromJsonAsync<ShopAffiliationAcknowledgementV1>())!.Status);
        }
        return [.. outcomes];
    }

    private static async Task WaitForMerchantReceiptAsync(HttpClient owner, string path)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while ((await owner.GetFromJsonAsync<JsonElement>(path, deadline.Token))
            .GetProperty("status").GetString() is not ("Applied" or "NeedsReview"))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);
        }
    }

    /// <summary>Holds back the merchant's deliveries for the watched requests and keeps each signed body.</summary>
    private sealed class CaptureDeliveries : DelegatingHandler
    {
        private readonly ConcurrentDictionary<Guid, byte> _watched = new();
        private readonly ConcurrentDictionary<Guid, byte[]> _bodies = new();
        private volatile bool _forward;

        internal void Watch(Guid request) => _watched.TryAdd(request, 0);
        internal void Forward() => _forward = true;

        internal CaptureDeliveries Attach(HttpMessageHandler inner)
        {
            InnerHandler = inner;
            return this;
        }

        internal async Task<byte[][]> BodiesAsync(int count)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (_bodies.Count < count)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);
            }

            return [.. _bodies.Values];
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_forward || request.RequestUri?.AbsolutePath != DeliveryPath)
            {
                return await base.SendAsync(request, cancellationToken);
            }

            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            var decision = ReadDecision(body);
            if (!_watched.ContainsKey(decision.RequestId))
            {
                return await base.SendAsync(request, cancellationToken);
            }

            // Leave the decision pending at the merchant while the test delivers it directly.
            _bodies.TryAdd(decision.RequestId, body);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }
}
