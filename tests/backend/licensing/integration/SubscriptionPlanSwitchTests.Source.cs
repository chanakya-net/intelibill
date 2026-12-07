using System.Net;
using System.Net.Http.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SubscriptionPlanSwitchTests
{
    [Fact]
    public async Task PeriodOrPlanChangesCreditTheCurrentTermWhileRepricingTheSamePlanRenews()
    {
        await using var fixture = await StartAsync(database, April1);
        var package = await fixture.PackageAsync(1);
        var (original, prior) = await PurchaseAsync(package, "Month");
        await DrainAsync(fixture);
        fixture.At(April11);

        var annual = await RenewalQuoteAsync(package, prior, "Year");
        Assert.Equal(CheckoutPlanSwitchV1.Rule, annual.StartRule);
        Assert.Equal(8000L, annual.PlanSwitch!.CreditPaise);
        Assert.Equal(original.Capacity, annual.Capacity);
        var alternative = await CheckoutQuoteTests.PublishPlanAsync(fixture.Checkout.Trial, monthlyPricePaise: 25000);
        var different = await RenewalQuoteAsync(package with { Plan = alternative }, prior, "Month");
        Assert.Equal(original.Capacity, different.Capacity);
        Assert.Equal(17000L, different.AmountPaise);
        Assert.Equal(CheckoutPlanSwitchV1.Rule, different.StartRule);

        var repriced = await CheckoutQuoteTests.PublishPlanAsync(fixture.Checkout.Trial, original.PlanId, package.Plan,
            monthlyPricePaise: 25000);
        var renewal = await RenewalQuoteAsync(package with { Plan = repriced }, prior, "Month");
        Assert.Null(renewal.PlanSwitch);
        Assert.Equal("PriorPaidThrough", renewal.StartRule);
        Assert.Equal(25000L, renewal.AmountPaise);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(3, 1)]
    public async Task LowerCapacityPlanCoveredByCreditExplainsWhyExistingTermContinues(int shops, int members)
    {
        await using var fixture = await StartAsync(database, April1);
        var package = await fixture.PackageAsync(2);
        var (_, term) = await PurchaseAsync(package, "Month");
        await DrainAsync(fixture);
        fixture.At(April11);
        var plan = await CapacityReductionTests.PublishReductionPlanAsync(
            fixture, shops == 1 ? "single-shop" : "multi-shop", "Smaller", shops, members, 7000L);
        using var refused = await TryRenewalQuoteAsync(package with { Plan = plan }, term, "Month");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(CheckoutOrdersV1.CreditCoversPrice, await CatalogueAdminFixture.CodeAsync(refused));
        Assert.Equal(1L, await fixture.CountAsync("checkout_orders"));
    }

    [Fact]
    public async Task PriorRefundRequestPreservesTheFrozenQuoteButPreventsNewCreditOrAcceptance()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, April1);
        var (package, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        fixture.At(April11);
        var path = CheckoutQuoteTests.OrdersPath(package.Account);
        var client = package.Payer.Client;
        var command = new CreateCheckoutQuoteV1(Guid.NewGuid(), package.Plan, "Month", [], 0, 1, prior);
        var quote = await CheckoutQuoteTests.CreateQuoteAsync(client, package.Account, command);

        var original = Assert.IsType<Guid>(await fixture.ScalarAsync(
            $"SELECT order_id FROM payment_fulfilments WHERE term_id='{prior:D}'"));
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(client, package.Account, original);
        await RefundApprovalTests.RequestRefundAsync(package, original, confirmation, 10000);
        fixture.At(April11.AddMinutes(1));
        using var replay = await client.PostAsJsonAsync(path, command);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(quote, await replay.Content.ReadFromJsonAsync<CheckoutQuoteV1>());
        Assert.Equal(quote, await client.GetFromJsonAsync<CheckoutQuoteV1>($"{path}/{quote.OrderId:D}"));
        using var refused = await client.PostAsJsonAsync(CheckoutQuoteTests.AcceptPath(quote), CheckoutQuoteTests.Accept(quote));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(CheckoutOrdersV1.SourceChanged, await CatalogueAdminFixture.CodeAsync(refused));
        using var another = await client.PostAsJsonAsync(path, command with { OperationKey = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, another.StatusCode);
        Assert.Equal(CheckoutOrdersV1.Invalid, await CatalogueAdminFixture.CodeAsync(another));
    }
}
