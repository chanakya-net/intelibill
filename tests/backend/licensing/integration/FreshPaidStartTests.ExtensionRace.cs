using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalTests;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// A trial extension and the paid fulfilment converting that trial meet at the billing-account lock. A table fence
/// pauses whichever side took the lock first, so the other side is provably waiting behind it; exactly one wins.
/// </summary>
public sealed partial class FreshPaidStartTests
{
    [Fact]
    public async Task ExtensionWaitingBehindTheConversionIsRefused()
    {
        await using var fixture = await StartAsync(database, March31);
        var (package, quote, attempt, extension) = await ConvertibleTrialAsync(fixture);

        await using var fence = await SimulatorPurchaseTests.FenceAsync(fixture.Checkout, "payment_fulfilments");
        var verify = VerifyAsync(package, quote, attempt);
        await SimulatorPurchaseTests.WaitForBlockedChainAsync(fixture.Checkout, fence.Pid, 1);
        var extend = ComplimentaryGrantFixture.PostAsync(fixture.Checkout.Trial.CatalogueManager!, extension.Path, extension.Command);
        await SimulatorPurchaseTests.WaitForBlockedChainAsync(fixture.Checkout, fence.Pid, 2);
        await fence.ReleaseAsync();

        using var verified = await verify;
        SimulatorPurchaseFixture.AssertStatus(await AccessStatusFixture.ReadAsync(verified), "Verified", "Fulfilled", "Applying");
        using var refused = await extend;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("TrialExtension.NotEligible", await CatalogueAdminFixture.CodeAsync(refused));
        Assert.Equal(1L, await fixture.CountAsync("payment_trial_conversions", $"shop_id = '{package.Payer.ShopId:D}'"));
        Assert.Equal(0L, await fixture.CountAsync("trial_extensions"));
    }

    [Fact]
    public async Task ConversionWaitingBehindTheExtensionRetainsMoneyForReview()
    {
        await using var fixture = await StartAsync(database, March31);
        var (package, quote, attempt, extension) = await ConvertibleTrialAsync(fixture);

        await using var fence = await SimulatorPurchaseTests.FenceAsync(fixture.Checkout, "trial_extensions");
        var extend = ComplimentaryGrantFixture.PostAsync(fixture.Checkout.Trial.CatalogueManager!, extension.Path, extension.Command);
        await SimulatorPurchaseTests.WaitForBlockedChainAsync(fixture.Checkout, fence.Pid, 1);
        var verify = VerifyAsync(package, quote, attempt);
        await SimulatorPurchaseTests.WaitForBlockedChainAsync(fixture.Checkout, fence.Pid, 2);
        await fence.ReleaseAsync();

        using var extended = await extend;
        Assert.Equal(HttpStatusCode.Created, extended.StatusCode);
        using var verified = await verify;
        SimulatorPurchaseFixture.AssertStatus(await AccessStatusFixture.ReadAsync(verified), "Verified", "NeedsReview", "NotApplicable");
        Assert.Equal(0L, await fixture.CountAsync("payment_trial_conversions"));
        Assert.Equal(0L, await fixture.CountAsync("payment_fulfilments", $"order_id = '{quote.OrderId:D}'"));
        Assert.Equal(1L, await fixture.CountAsync("trial_extensions"));
    }

    private static Task<HttpResponseMessage> VerifyAsync(Package package, CheckoutQuoteV1 quote, Guid attempt) =>
        package.Payer.Client.PostAsJsonAsync(SimulatorPurchaseFixture.VerifyPath(quote, attempt), new { launcherOutcome = (string?)null });

    private sealed record ExtensionRequest(string Path, object Command);

    /// <summary>A trialled shop with a captured conversion payment and a previewed extension, both ready to confirm.</summary>
    private static async Task<(Package Package, CheckoutQuoteV1 Quote, Guid Attempt, ExtensionRequest Extension)>
        ConvertibleTrialAsync(SubscriptionRenewalFixture fixture)
    {
        var package = await fixture.PackageAsync(1);
        await ApplyTrialAsync(fixture, package.Payer);
        fixture.At(March31.AddDays(1));
        var quote = await AcceptAsync(package, await FirstQuoteAsync(package, "Month"));
        var attempt = await StartPaymentAsync(package, quote);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, quote, attempt);

        var trialEnd = (DateTime)(await fixture.ScalarAsync(
            $"SELECT ends_at FROM trial_history WHERE shop_id = '{package.Payer.ShopId:D}'"))!;
        var endsAt = new DateTimeOffset(trialEnd, TimeSpan.Zero).AddDays(1);
        var path = $"/api/admin/accounts/{package.Account:D}/shops/{package.Payer.ShopId:D}/trial-extensions";
        const string reason = "Evaluation was delayed";
        const string reviewReference = "RACE-CONVERSION";
        using var reviewed = await ComplimentaryGrantFixture.PostAsync(fixture.Checkout.Trial.CatalogueManager!, path + "/preview",
            new { endsAt, reason, reviewReference });
        Assert.True(reviewed.StatusCode == HttpStatusCode.OK, await reviewed.Content.ReadAsStringAsync());
        var preview = JsonSerializer.Deserialize<JsonElement>(await reviewed.Content.ReadAsStringAsync());
        var command = new
        {
            endsAt,
            reason,
            reviewReference,
            operationKey = Guid.NewGuid(),
            confirmed = true,
            currentVersion = preview.GetProperty("currentVersion").GetInt64(),
            sourceHash = preview.GetProperty("sourceHash").GetString(),
        };
        return (package, quote, attempt, new ExtensionRequest(path, command));
    }
}
