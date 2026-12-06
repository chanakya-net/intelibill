using System.Net;
using System.Net.Http.Json;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SubscriptionPlanSwitchTests(
    LicensingPostgreSqlFixture database,
    ITestOutputHelper output) : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly DateTimeOffset April1 = SubscriptionRenewalTests.Utc("2027-04-01T04:30:00Z");
    private static readonly DateTimeOffset April11 = April1.AddDays(10);

    [Theory]
    [InlineData("Month", 280000L)]
    [InlineData("Year", 2980000L)]
    public async Task OwnerAppliesUnusedValueOnceAndStartsTheSelectedPeriod(string period, long amountDue)
    {
        await using var fixture = await StartAsync(database, April1);
        var (upgrade, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        fixture.At(April11);

        var quote = await RenewalQuoteAsync(upgrade, prior, period);
        Assert.Equal("PlanSwitch", quote.StartRule);
        Assert.Equal(amountDue, quote.AmountPaise);
        Assert.Equal(10, quote.Capacity);
        Assert.NotNull(quote.PlanSwitch);
        Assert.Equal(20000L, quote.PlanSwitch.CreditPaise);
        Assert.Equal(amountDue + 20000L, quote.PlanSwitch.NewPricePaise);
        var sameSource = await RenewalQuoteAsync(upgrade, prior, period);
        var accepted = await AcceptAsync(upgrade, quote);
        var verified = await PayAsync(upgrade, accepted);
        SimulatorPurchaseFixture.AssertStatus(verified, "Verified", "Fulfilled", "Applying");
        await DrainAsync(fixture);
        SimulatorPurchaseFixture.AssertStatus(await SimulatorPurchaseFixture.StatusAsync(upgrade.Payer.Client, accepted),
            "Verified", "Fulfilled", "Applied");

        var newEnd = period == "Month" ? April11.AddMonths(1) : April11.AddYears(1);
        Assert.Equal(April11, verified.GetProperty("termStartsAt").GetDateTimeOffset());
        Assert.Equal(newEnd, verified.GetProperty("termEndsAt").GetDateTimeOffset());
        var successor = verified.GetProperty("termId").GetGuid();
        var shop = await ShopTermAsync(upgrade, upgrade.Payer);
        Assert.Equal(successor, shop.GetProperty("termId").GetGuid());
        Assert.Equal(10, shop.GetProperty("purchasedCapacity").GetInt32());
        Assert.Equal(newEnd, shop.GetProperty("paidThrough").GetDateTimeOffset());
        Assert.Equal(amountDue + 20000, await fixture.ScalarAsync(
            $"SELECT price_paise FROM subscription_term_facts WHERE term_id = '{successor:D}'"));
        Assert.Equal(amountDue, await fixture.ScalarAsync(
            $"SELECT amount_paise FROM verified_payments WHERE order_id = '{quote.OrderId:D}'"));
        Assert.Equal(April11.UtcDateTime, await fixture.ScalarAsync(
            $"SELECT public.term_effective_access_end('{upgrade.Account:D}', '{prior:D}')"));
        using var stale = await upgrade.Payer.Client.PostAsJsonAsync(
            CheckoutQuoteTests.AcceptPath(sameSource), CheckoutQuoteTests.Accept(sameSource));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments", $"predecessor_term_id = '{prior:D}'"));
        Assert.NotNull(accepted.Acceptance);
        var replay = CheckoutQuoteTests.Accept(quote) with { OperationKey = accepted.Acceptance.OperationKey };
        using var repeated = await upgrade.Payer.Client.PostAsJsonAsync(CheckoutQuoteTests.AcceptPath(quote), replay);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        var renewal = await RenewalQuoteAsync(upgrade, successor, period);
        Assert.Equal("PriorPaidThrough", renewal.StartRule);
        Assert.Equal(newEnd, renewal.PreviewStartsAt);
    }

    [Fact]
    public async Task ShorterNewTermExpiresWithoutResumingTheReplacedYear()
    {
        await using var fixture = await StartAsync(database, April1);
        var (package, prior) = await BuySingleAndPublishUpgradeAsync(fixture, initialPeriod: "Year");
        fixture.At(April11);
        var quote = await RenewalQuoteAsync(package, prior, "Month");
        Assert.Equal("PlanSwitch", quote.StartRule);
        Assert.InRange(quote.AmountPaise, 1L, 300000L);
        var accepted = await AcceptAsync(package, quote);
        var paid = await PayAsync(package, accepted);
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "Fulfilled", "Applying");
        var newEnd = April11.AddMonths(1);
        Assert.Equal(newEnd, paid.GetProperty("termEndsAt").GetDateTimeOffset());
        fixture.At(newEnd.AddDays(8));
        var shop = await ShopTermAsync(package, package.Payer);
        Assert.Equal("Expired", shop.GetProperty("state").GetString());
        Assert.Equal(paid.GetProperty("termId").GetGuid(), shop.GetProperty("termId").GetGuid());
        Assert.Equal(April11.UtcDateTime, await fixture.ScalarAsync(
            $"SELECT public.term_effective_paid_through('{package.Account:D}', '{prior:D}')"));
    }

    [Fact]
    public async Task OnlyTheAccountOwnerCanReviewAndPurchaseALargerPackage()
    {
        await using var fixture = await StartAsync(database, April1);
        var (package, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        fixture.At(April11);
        var quote = await RenewalQuoteAsync(package, prior, "Month");
        var manager = await AccessStatusFixture.SignInAsync(fixture.Hosts, Intelibill.Domain.Enums.ShopRole.Owner);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO billing_account_members (id, account_id, merchant_user_id, role, status, revision, created_at)
            VALUES ('{Guid.NewGuid():D}', '{package.Account:D}', '{manager.UserId:D}', 2, 1, 1, now())
            """);

        using var create = await TryRenewalQuoteAsync(package with { Payer = manager }, prior, "Month");
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        var path = $"{CheckoutQuoteTests.OrdersPath(package.Account)}/{quote.OrderId:D}";
        using var read = await manager.Client.GetAsync(new Uri(path, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        using var accept = await manager.Client.PostAsJsonAsync(CheckoutQuoteTests.AcceptPath(quote), CheckoutQuoteTests.Accept(quote));
        Assert.Equal(HttpStatusCode.Forbidden, accept.StatusCode);
        var accepted = await AcceptAsync(package, quote);
        await SimulatorPurchaseFixture.StartAsync(manager.Client, accepted, HttpStatusCode.Forbidden);
        Assert.Equal(0L, await fixture.CountAsync("payment_attempts", $"order_id = '{quote.OrderId:D}'"));
    }

    [Fact]
    public async Task CompetingOnlineCaptureCannotReuseCreditAlreadyAppliedByBankPayment()
    {
        await using var fixture = await StartAsync(database, April1, ManualPaymentTests.Settings);
        var (package, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        fixture.At(April11);
        var online = await AcceptAsync(package, await RenewalQuoteAsync(package, prior, "Month"));
        var bank = await AcceptAsync(package, await RenewalQuoteAsync(package, prior, "Year"));
        var attempt = await StartPaymentAsync(package, online);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, online, attempt);

        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var confirmed = await SubscriptionRenewalTests.ConfirmManualAsync(billing, bank, April11);
        Assert.Equal("Fulfilled", confirmed.GetProperty("fulfilment").GetString());
        var competing = await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, online, attempt);
        SimulatorPurchaseFixture.AssertStatus(competing, "Verified", "NeedsReview", "NotApplicable");
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments", $"predecessor_term_id = '{prior:D}'"));
        Assert.Equal(20000L, await fixture.ScalarAsync(
            $"SELECT amount_paise FROM plan_switch_credit_allocations WHERE order_id = '{bank.OrderId:D}'"));
        await DrainAsync(fixture);
        var paid = await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, bank);
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "Fulfilled", "Applied");
        Assert.Equal(April11.AddYears(1), paid.GetProperty("termEndsAt").GetDateTimeOffset());
    }

    [Theory]
    [InlineData(15)]
    [InlineData(28800)]
    public async Task VerificationAfterTheCreditWindowRetainsFundsForReview(int minutesAfterQuote)
    {
        await using var fixture = await StartAsync(database, April1);
        var (package, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        fixture.At(April11);
        var quote = await AcceptAsync(package, await RenewalQuoteAsync(package, prior, "Month"));
        var attempt = await StartPaymentAsync(package, quote);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, quote, attempt);

        fixture.At(April11.AddMinutes(minutesAfterQuote));
        var status = await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, quote, attempt);
        SimulatorPurchaseFixture.AssertStatus(status, "Verified", "NeedsReview", "NotApplicable");
        Assert.Equal(1L, await fixture.CountAsync("verified_payments", $"order_id = '{quote.OrderId:D}'"));
        Assert.Equal(0L, await fixture.CountAsync("payment_fulfilments", $"predecessor_term_id = '{prior:D}'"));
    }

    [Theory]
    [InlineData(20000L)]
    [InlineData(19999L)]
    public async Task CreditCoveringTheNewPriceKeepsTheCurrentTerm(long price)
    {
        await using var fixture = await StartAsync(database, April1);
        var (upgrade, prior) = await BuySingleAndPublishUpgradeAsync(fixture, price);
        fixture.At(April11);
        using var denied = await TryRenewalQuoteAsync(upgrade, prior, "Month");
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal("Billing.CheckoutCreditCoversPrice", await CatalogueAdminFixture.CodeAsync(denied));
        Assert.Equal(1L, await fixture.CountAsync("checkout_orders"));
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments"));
        Assert.Equal(prior, (await ShopTermAsync(upgrade, upgrade.Payer)).GetProperty("termId").GetGuid());
    }

    private static async Task<(Package Upgrade, Guid Prior)> BuySingleAndPublishUpgradeAsync(
        SubscriptionRenewalFixture fixture, long monthlyPrice = 300000L, string initialPeriod = "Month")
    {
        var package = await fixture.PackageAsync(1);
        var single = await CapacityReductionTests.PublishReductionPlanAsync(fixture, "single-shop", "Single", 1, 1, 30000L);
        var (_, prior) = await PurchaseAsync(package with { Plan = single }, initialPeriod);
        await DrainAsync(fixture);
        var target = await CapacityReductionTests.PublishReductionPlanAsync(fixture, "multi-shop", "Multi-Unlimited", 10, 10, monthlyPrice);
        return (package with { Plan = target }, prior);
    }

    private static async Task DrainAsync(SubscriptionRenewalFixture fixture)
    {
        await fixture.Checkout.Delivery.DrainAsync(source: true);
        await fixture.Checkout.Delivery.DrainAsync(source: false);
    }
}
