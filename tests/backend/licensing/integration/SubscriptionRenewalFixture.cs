using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Renewal fixture over the real simulator purchase pipeline. Quote/acceptance/capture and fulfilment/status use the
/// same fixed clock so every boundary is exact; identity, MFA and
/// delivery signing keep their own clocks.
/// </summary>
internal sealed class SubscriptionRenewalFixture(SimulatorPurchaseFixture checkout) : IAsyncDisposable
{
    internal SimulatorPurchaseFixture Checkout { get; } = checkout;
    internal AccessStatusFixture.Hosts Hosts => Checkout.Hosts;

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    internal static async Task<SubscriptionRenewalFixture> StartAsync(LicensingPostgreSqlFixture database, DateTimeOffset at,
        IReadOnlyDictionary<string, string?>? settings = null, bool browser = false, Action<IServiceCollection>? services = null,
        HttpMessageHandler? razorpayHandler = null, bool observeDelegation = false)
#pragma warning restore IB1004
    {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var checkout = await SimulatorPurchaseFixture.StartAsync(
            database,
            new BillingDelegationClock { Now = at },
            settings,
            services,
            browser,
            razorpayHandler: razorpayHandler,
            observeDelegation: observeDelegation);
#pragma warning restore CA2000
        var fixture = new SubscriptionRenewalFixture(checkout);
        fixture.At(at);
        return fixture;
    }

    /// <summary>Moves the shared checkout and lifecycle clock to one instant.</summary>
    internal void At(DateTimeOffset at)
    {
        Checkout.CheckoutClock.Now = at;
    }

    internal async Task<Package> PackageAsync(int count, string[]? names = null, int? tradingIndex = null)
    {
        var payer = await SignInAsync(Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(payer.Client, "Renewal Fixture");
        var shops = new List<Merchant> { payer };
        for (var index = 1; index < count; index++)
        {
            shops.Add(index == tradingIndex ? await CreateTradingShopAsync(Hosts) : await SignInAsync(Hosts, ShopRole.Owner));
        }

        foreach (var (shop, index) in shops.Select((shop, index) => (shop, index)))
        {
            if (names is not null)
            {
                await LicensingPostgreSqlFixture.ExecuteAsync(Checkout.Delivery.MerchantDb,
                    $"UPDATE shops SET name = '{names[index]}' WHERE id = '{shop.ShopId:D}'");
            }

            await EntitlementDeliveryFixture.LinkAsync(account, payer, shop);
        }
        await Checkout.Delivery.DrainAsync(source: true);
        await Checkout.Delivery.DrainAsync(source: false);
        var plan = await CheckoutQuoteTests.PublishPlanAsync(Checkout.Trial);
        return new(payer, account, [.. shops], plan);
    }

    internal static Task<CheckoutQuoteV1> FirstQuoteAsync(Package package, string period) =>
        CheckoutQuoteTests.CreateQuoteAsync(package.Payer.Client, package.Account, new(Guid.NewGuid(), package.Plan, period,
            [.. package.Shops.Select(shop => shop.ShopId)], 0, 1));

    internal static Task<CheckoutQuoteV1> RenewalQuoteAsync(Package package, Guid term, string period) =>
        CheckoutQuoteTests.CreateQuoteAsync(package.Payer.Client, package.Account,
            new(Guid.NewGuid(), package.Plan, period, [], 0, 1, term));

    internal static async Task<HttpResponseMessage> TryRenewalQuoteAsync(Package package, Guid term, string period) =>
        await package.Payer.Client.PostAsJsonAsync(CheckoutQuoteTests.OrdersPath(package.Account),
            new CreateCheckoutQuoteV1(Guid.NewGuid(), package.Plan, period, [], 0, 1, term));

    internal static async Task<CheckoutQuoteV1> AcceptAsync(Package package, CheckoutQuoteV1 quote)
    {
        using var accepted = await package.Payer.Client.PostAsJsonAsync(
            CheckoutQuoteTests.AcceptPath(quote),
            CheckoutQuoteTests.Accept(quote));
        Assert.True(accepted.StatusCode == HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync());
        return (await accepted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!;
    }

    /// <summary>Accepted quote → started attempt → simulator capture now → server verification.</summary>
    internal static async Task<JsonElement> PayAsync(Package package, CheckoutQuoteV1 quote)
    {
        var attempt = await StartPaymentAsync(package, quote);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, quote, attempt);
        return await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, quote, attempt);
    }

    internal static async Task<Guid> StartPaymentAsync(Package package, CheckoutQuoteV1 quote) =>
        (await SimulatorPurchaseFixture.StartAsync(package.Payer.Client, quote, HttpStatusCode.Created)).GetProperty("attemptId").GetGuid();

    internal static async Task<(CheckoutQuoteV1 Quote, Guid Term)> PurchaseAsync(Package package, string period)
    {
        var quote = await AcceptAsync(package, await FirstQuoteAsync(package, period));
        var paid = await PayAsync(package, quote);
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "Fulfilled", "Applying");
        return (quote, paid.GetProperty("termId").GetGuid());
    }

    internal static async Task<(CheckoutQuoteV1 Quote, JsonElement Status)> RenewAsync(Package package, Guid term, string period)
    {
        var quote = await AcceptAsync(package, await RenewalQuoteAsync(package, term, period));
        return (quote, await PayAsync(package, quote));
    }

#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    internal static async Task<JsonElement> ShopTermAsync(Package package, Merchant shop) =>
#pragma warning restore IDE0060
        (await ReadAsync(await ShopStatusAsync(shop.Client, shop.ShopId))).GetProperty("term");

    internal async Task<object?> ScalarAsync(string sql) =>
        await LicensingPostgreSqlFixture.ReadScalarAsync(Hosts.LicensingOwner, sql);

    internal Task<long> CountAsync(string table, string where = "true") => Checkout.CountAsync(table, where);

    public ValueTask DisposeAsync() => Checkout.DisposeAsync();

    internal sealed record Package(Merchant Payer, Guid Account, Merchant[] Shops, Guid Plan);
}
