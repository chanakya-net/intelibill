using System.Net;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ManualPaymentTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task OpenBillingStreamObservesCommittedReceiptAndRejectsAnotherAccount()
#pragma warning restore CA1506
    {
        await using var renewal = await RefundApprovalTests.StartAsync(database, RefundApprovalTests.Instant, Settings);
        var fixture = renewal.Checkout;
        var (payer, account, _, order) = await fixture.AcceptedQuoteAsync(1);
        using var billing = await SignInBillingAsync(fixture);
        await CheckObservationProofAsync(fixture, payer.UserId);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using (var publicHub = Connect(fixture, payer))
        {
            await publicHub.StartAsync(timeout.Token);
            await using var publicView = publicHub.StreamAsync<JsonElement>(
                "WatchBilling",
                (Guid?)null,
                timeout.Token).GetAsyncEnumerator();
            Assert.True(await publicView.MoveNextAsync());
            Assert.Equal(JsonValueKind.Null, publicView.Current.GetProperty("account").ValueKind);
            Assert.True(Guid.TryParseExact(publicView.Current.GetProperty("memberships").GetString(), "N", out _));
        }
        await using (var foreignHub = Connect(fixture, payer))
        {
            await foreignHub.StartAsync(timeout.Token);
            await using var foreign = foreignHub.StreamAsync<JsonElement>(
                "WatchBilling",
                Guid.NewGuid(),
                timeout.Token).GetAsyncEnumerator();
            var refused = await Assert.ThrowsAsync<HubException>(async () => await foreign.MoveNextAsync());
            Assert.Contains("Billing.AccessDenied", refused.Message, StringComparison.Ordinal);
        }
        await using var hub = Connect(fixture, payer);
        await hub.StartAsync(timeout.Token);
        await using var stream = hub.StreamAsync<JsonElement>("WatchBilling", account, timeout.Token).GetAsyncEnumerator();
        Assert.True(await stream.MoveNextAsync());
        var initial = stream.Current;
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("memberships").ValueKind);
        var command = Receipt(order, RefundApprovalTests.Instant);
        await AssertRolledBackReceiptAsync(fixture, billing, order, command);
        using var paid = await ComplimentaryGrantFixture.PostAsync(billing, Path(order), command);
        Assert.True(paid.StatusCode == HttpStatusCode.Created, await paid.Content.ReadAsStringAsync());
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(initial.GetProperty("catalogue").GetString(), stream.Current.GetProperty("catalogue").GetString());
        var paidStamp = stream.Current.GetProperty("account").GetString();
        Assert.NotEqual(initial.GetProperty("account").GetString(), paidStamp);
        using var replay = await ComplimentaryGrantFixture.PostAsync(billing, Path(order), command);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        await using var replica = fixture.Hosts.Merchant.WithWebHostBuilder(_ => { });
        await using var reconnected = Connect(fixture, payer, replica.Server);
        await reconnected.StartAsync(timeout.Token);
        await using var recovered = reconnected.StreamAsync<JsonElement>("WatchBilling", account, timeout.Token).GetAsyncEnumerator();
        Assert.True(await recovered.MoveNextAsync());
        Assert.Equal(paidStamp, recovered.Current.GetProperty("account").GetString());
        var durableReads = await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.Hosts.LicensingOwner, """
            SELECT count(*) FROM public.merchant_billing_delegation_uses
            WHERE action IN ('billing.changes.catalogue','billing.changes.account')
            """);
        Assert.Equal(0L, durableReads);
    }

    private static HubConnection Connect(SimulatorPurchaseFixture fixture, AccessStatusFixture.Merchant payer,
        Microsoft.AspNetCore.TestHost.TestServer? replica = null)
    {
        var websocket = (replica ?? fixture.Hosts.Merchant.Server).CreateWebSocketClient();
        websocket.ConfigureRequest = request => request.Headers.Authorization = payer.Client.DefaultRequestHeaders.Authorization!
            .ToString();
        return new HubConnectionBuilder().WithUrl(new Uri("https://localhost/hubs/billing-updates"), options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            options.SkipNegotiation = true;
            options.WebSocketFactory = async (context, token) => await websocket.ConnectAsync(context.Uri, token);
        }).Build();
    }

    private static async Task AssertRolledBackReceiptAsync(SimulatorPurchaseFixture fixture, SessionRefreshCookieBrowser billing,
        CheckoutQuoteV1 order, object command)
    {
        var owner = fixture.Hosts.LicensingOwner;
        Task<object?> Revision() => fixture.Delivery.SourceScalarAsync($"""
            SELECT stamp FROM public.billing_change_versions WHERE account_id='{order.AccountId:D}' AND NOT owner_only
            """);
        var before = await Revision();
        await LicensingPostgreSqlFixture.ExecuteAsync(owner, """
            CREATE TRIGGER fixture_refuse_change BEFORE UPDATE ON public.billing_finance_cursor
                FOR EACH ROW EXECUTE FUNCTION public.retain_entitlement_evidence();
            """);
        try
        {
            using var refused = await ComplimentaryGrantFixture.PostAsync(billing, Path(order), command);
            Assert.False(refused.IsSuccessStatusCode);
            Assert.Equal(before, await Revision());
            Assert.Equal(0L, await fixture.CountAsync("payment_confirmations"));
        }
        finally
        {
            await LicensingPostgreSqlFixture.ExecuteAsync(owner, "DROP TRIGGER fixture_refuse_change ON public.billing_finance_cursor");
        }
    }

    private static async Task CheckObservationProofAsync(SimulatorPurchaseFixture fixture, Guid actor)
    {
        var issuer = fixture.Hosts.Fixture;
        using var client = fixture.Hosts.Licensing.CreateClient();
        BillingAccountsFixture.ActorAssertion Sign(int lifetime, int offset = 0) =>
            BillingAccountsFixture.Sign(issuer, actor, BillingChangeStampsV1.CatalogueAction, [], claims =>
            {
                var issued = issuer.Clock.Now.ToUnixTimeSeconds() + offset;
                claims["iat"] = issued;
                claims["nbf"] = issued;
                claims["exp"] = issued + lifetime;
                claims["path"] = BillingChangeStampsV1.Root;
            });
        foreach (var invalid in new[] { Sign(60), Sign(5, -5), Sign(5, 1) })
        {
            using var denied = await BillingAccountsFixture.SendAsync(client, invalid, path: BillingChangeStampsV1.Root);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }
        var observed = Sign(BillingChangeStampsV1.LifetimeSeconds);
        using var wrongPath = await BillingAccountsFixture.SendAsync(client, observed, path: MerchantBillingDelegationV1.AccountsPath);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPath.StatusCode);
        using var unexpectedBody = await BillingAccountsFixture.SendAsync(client, observed, [1], BillingChangeStampsV1.Root);
        Assert.Equal(HttpStatusCode.Unauthorized, unexpectedBody.StatusCode);
        using var valid = await BillingAccountsFixture.SendAsync(client, observed, path: BillingChangeStampsV1.Root);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        using var repeated = await BillingAccountsFixture.SendAsync(client, observed, path: BillingChangeStampsV1.Root);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
    }
}
