using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class SubscriptionPlanSwitchTests
#pragma warning restore CA1506
{
    public static bool BrowserEnabled => Environment.GetEnvironmentVariable("PLAN_SWITCH_RUN_BROWSER") == "1";

    [Fact(Skip = "Requires the built merchant web and Chromium.", SkipUnless = nameof(BrowserEnabled))]
    [Trait("Category", "Browser")]
    public async Task OwnerReviewsCreditAndPaysForNewAnnualTermInChromium()
    {
        const string config = "../../../tests/backend/licensing/browser/playwright.plan-switch.config.ts";
        var evidence = Environment.GetEnvironmentVariable("PLAN_SWITCH_EVIDENCE");
        Assert.False(string.IsNullOrWhiteSpace(evidence));
        Directory.CreateDirectory(evidence);
        await using var fixture = await StartAsync(database, April1, browser: true);
        var (upgrade, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        fixture.At(April11);
        var frontend = Path.Combine(ProjectPaths.Root, "src/frontend/intelibill");
        using var staged = new MerchantWebBuild(frontend);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var ct = timeout.Token;
        await using var web = await StartMerchantWebAsync(staged.Root, upgrade.Payer.Client.BaseAddress!, ct);
        var targets = new Dictionary<string, string>
        {
            ["WEB"] = web.Origin,
            ["ACCOUNT"] = upgrade.Account.ToString("D"),
            ["TARGET"] = upgrade.Plan.ToString("D"),
            ["OWNER"] = upgrade.Payer.Email,
            ["PASSWORD"] = BillingDelegationTests.Password,
            ["EVIDENCE"] = evidence,
        };
        await RefundApprovalBrowserTests.RunBrowserAsync(frontend, targets, "purchase", evidence, config, "PLAN_SWITCH_", output, ct);
        var order = Assert.IsType<Guid>(await fixture.ScalarAsync(
            $"SELECT order_id FROM payment_fulfilments WHERE predecessor_term_id = '{prior:D}'"));
        targets["ORDER"] = order.ToString("D");
        var quotePath = $"{CheckoutQuoteTests.OrdersPath(upgrade.Account)}/{order:D}";
        var quote = await upgrade.Payer.Client.GetStringAsync(new Uri(quotePath, UriKind.Relative), ct);
        await File.WriteAllTextAsync(Path.Combine(evidence, "quote.json"), quote, ct);
        await DrainAsync(fixture);
        await RefundApprovalBrowserTests.RunBrowserAsync(frontend, targets, "applied", evidence, config, "PLAN_SWITCH_", output, ct);
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments", $"predecessor_term_id = '{prior:D}'"));
    }
}
