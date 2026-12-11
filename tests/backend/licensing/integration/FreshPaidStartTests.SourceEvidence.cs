using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class FreshPaidStartTests
{
    [Fact]
    public async Task MixedPackageKeepsTrialUntilTheRoundedPaidStartAndNeedsItsSignedDelivery()
    {
        await using var fixture = await StartAsync(database, March31);
        var package = await fixture.PackageAsync(2);
        await ApplyTrialAsync(fixture, package.Payer);
        var original = await TrialExtensionTests.OriginalFactsAsync(fixture.Checkout.Trial, package.Payer.ShopId);
        fixture.At(March31.AddDays(3));
        var quote = await AcceptAsync(package, await FirstQuoteAsync(package, "Year"));
        Assert.Equal(1, quote.FreshStart?.TrialShopCount);
        await CheckoutOrderEvidenceAssertions.AssertWrittenFromQuoteAsync(fixture.Hosts.LicensingOwner, quote);
        var attempt = await StartPaymentAsync(package, quote);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, quote, attempt);

        var ready = March31.AddDays(4).AddTicks(10);
        fixture.At(ready);
        var paid = await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, quote, attempt);
        var start = March31.AddDays(4).AddSeconds(1);
        Assert.Equal(start, paid.GetProperty("termStartsAt").GetDateTimeOffset());
        Assert.Equal(start.AddYears(1), paid.GetProperty("termEndsAt").GetDateTimeOffset());
        Assert.Equal("Trial", (await ShopTermAsync(package, package.Payer)).GetProperty("basis").GetString());
        Assert.Equal("Trial", (await fixture.Checkout.Delivery.LatestSnapshotAsync(package.Payer.ShopId)).Shop!.Basis);
        await DrainAsync(fixture);
        SimulatorPurchaseFixture.AssertStatus(
            await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, quote),
            "Verified",
            "Fulfilled",
            "Applying");

        fixture.At(start);
        await fixture.Checkout.Delivery.ScanAsync(source: true);
        await DrainAsync(fixture);
        SimulatorPurchaseFixture.AssertStatus(
            await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, quote),
            "Verified",
            "Fulfilled",
            "Applied");
        Assert.Equal("Paid", (await ShopTermAsync(package, package.Payer)).GetProperty("basis").GetString());
        Assert.Equal(original, await TrialExtensionTests.OriginalFactsAsync(fixture.Checkout.Trial, package.Payer.ShopId));
        Assert.Equal(1L, await fixture.CountAsync("payment_trial_conversions"));
        Assert.Equal(2L, await fixture.CountAsync("payment_fulfilment_shops", $"order_id = '{quote.OrderId:D}'"));
    }

    [Fact]
    public void FreshStartSourceHashMatchesCanonicalCorpus()
    {
        using var corpus = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectPaths.Root,
            "tests/contracts/licensing/paid-fresh-start-v1.json")));
        Assert.Equal(CheckoutOrdersV1.FreshStartPolicy, corpus.RootElement.GetProperty("policy").GetString());
        var examples = corpus.RootElement.GetProperty("trialSourceHashes").EnumerateArray().ToArray();
        var empty = new CheckoutSource([], null);
        var trial = new CheckoutTrialSource(Guid.Parse("00000000-0000-4000-8000-000000000001"),
            Guid.Parse("00000000-0000-4000-8000-000000000002"), 2, Utc("2027-04-17T04:30:00.123456Z"));
        var frozen = new CheckoutSource([], null, [trial]);
        Assert.Equal(examples[0].GetProperty("sha256").GetString(), empty.FreshStart().TrialSourceHash);
        Assert.Equal(examples[1].GetProperty("sha256").GetString(), frozen.FreshStart().TrialSourceHash);
        Assert.NotEqual(frozen.FreshStart(), (frozen with { Trials = [trial with { Revision = 3 }] }).FreshStart());
    }

    internal static async Task ApplyTrialAsync(SubscriptionRenewalFixture fixture, AccessStatusFixture.Merchant owner)
    {
        var trial = fixture.Checkout.Trial;
        using var licensing = fixture.Hosts.Licensing.CreateClient();
        var started = fixture.Hosts.StatusClock.Now;
        using var request = trial.Delivery(new ShopTrialConsentV1(Guid.NewGuid(), owner.ShopId, owner.UserId,
            Guid.NewGuid(), 0, 1, started, trial.Accept()));
        using var response = await licensing.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Applied", (await response.Content.ReadFromJsonAsync<ShopTrialDeliveryResultV1>())!.Status);
    }

    internal static async Task DrainAsync(SubscriptionRenewalFixture fixture)
    {
        await fixture.Checkout.Delivery.DrainAsync(source: true);
        await fixture.Checkout.Delivery.DrainAsync(source: false);
    }
}
