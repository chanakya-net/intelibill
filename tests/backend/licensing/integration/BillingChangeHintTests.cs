using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Intelibill.Application.Features.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class BillingChangeHintTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task AnOpenBillingStreamLearnsOfACommittedChangeFromLicensingInsteadOfPolling()
    {
        // The stream would not reread on its own within this test, so only a hint can deliver the second stamp.
        var extras = new Dictionary<string, string?>
        {
            ["BillingChangeHints:Enabled"] = "true",
            ["BillingChangeHints:Transports"] = "LongPolling",
            ["BillingChangeHints:IdleRecheckSeconds"] = "3600",
        };
        await using var delivery = await EntitlementDeliveryFixture.StartAsync(database, merchantExtras: extras);
        var hosts = delivery.Trial.Hosts;
        var payer = await SignInAsync(hosts);
        var account = await CreateAccountAsync(payer.Client);
        var signals = hosts.Merchant.Services.GetRequiredService<BillingChangeSignals>();
        await WaitUntilConnectedAsync(signals);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var hub = Connect(hosts.Merchant.Server, payer);
        await hub.StartAsync(timeout.Token);
        await using var stream = hub.StreamAsync<JsonElement>("WatchBilling", account, timeout.Token).GetAsyncEnumerator();
        Assert.True(await stream.MoveNextAsync());
        var initial = stream.Current.GetProperty("account").GetString();

        var manager = await SignInAsync(hosts);
        await OwnershipTransferTests.InviteManagerAsync(payer.Client, account, manager.Client, manager.Email);

        Assert.True(await stream.MoveNextAsync());
        Assert.NotEqual(initial, stream.Current.GetProperty("account").GetString());
        Assert.True(signals.Connected);
    }

    [Fact]
    public async Task ABillingChangeCommittedOnOneLicensingReplicaReachesTheHintPublisherOfAnother()
    {
        await using var delivery = await EntitlementDeliveryFixture.StartAsync(database);
        var hosts = delivery.Trial.Hosts;
        var heard = new RecordingPublisher();
        await using var replica = hosts.Licensing.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<IBillingChangeHintPublisher>(heard)));
        using var started = replica.CreateClient();
        await WaitUntilAsync(() => heard.Hints.Any(hint => hint.Everything), "The replica never started listening.");

        // Both requests commit on the first Licensing host, never on the replica.
        var payer = await SignInAsync(hosts);
        var account = await CreateAccountAsync(payer.Client);
        var manager = await SignInAsync(hosts);
        await OwnershipTransferTests.InviteManagerAsync(payer.Client, account, manager.Client, manager.Email);

        await WaitUntilAsync(
            () => heard.Hints.Any(hint => hint.Accounts.Contains(account)),
            "The replica never heard the billing change committed on the other host.");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(100);
        }

        Assert.True(condition(), because);
    }

    private sealed class RecordingPublisher : IBillingChangeHintPublisher
    {
        private readonly ConcurrentQueue<BillingChangeHintV1> _hints = new();

        public bool HasListeners => true;

        public IReadOnlyCollection<BillingChangeHintV1> Hints => _hints;

        public void Publish(BillingChangeHintV1 hint) => _hints.Enqueue(hint);
    }

    private static async Task WaitUntilConnectedAsync(BillingChangeSignals signals)
    {
        var elapsed = Stopwatch.StartNew();
        while (!signals.Connected && elapsed.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(100);
        }

        Assert.True(signals.Connected, "The merchant never connected to the Licensing billing change hints.");
    }

    private static HubConnection Connect(TestServer merchant, Merchant payer)
    {
        var websocket = merchant.CreateWebSocketClient();
        websocket.ConfigureRequest = request =>
            request.Headers.Authorization = payer.Client.DefaultRequestHeaders.Authorization!.ToString();
        return new HubConnectionBuilder().WithUrl(new Uri("https://localhost/hubs/billing-updates"), options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            options.SkipNegotiation = true;
            options.WebSocketFactory = async (context, token) => await websocket.ConnectAsync(context.Uri, token);
        }).Build();
    }
}
