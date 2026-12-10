using System.Net;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ProviderPaymentsContractTests
{
    private const string Providers = "/api/admin/payment-providers";

    [Fact]
    public async Task Provider_selection_and_routing_answer_the_platform_owner_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("PaymentProviders");
        await using var fixture = await SimulatorPurchaseFixture.StartAsync(database,
            new BillingDelegationClock { Now = SimulatorPurchaseFixture.WholeSecondStart }, ProviderSwitchTests.Settings());
        using var owner = await fixture.Trial.Catalogue.SignInOwnerAsync();

        await MatchAsync(goldens, "status before selection", await owner.SendAsync(HttpMethod.Get, Providers));
        var key = Guid.NewGuid();
        var selection = new { profileId = "a", operationKey = key, expectedRevision = 0, reason = "Select fixture A" };
        await MatchAsync(goldens, "selected", await ComplimentaryGrantFixture.PostAsync(owner, Providers + "/selection", selection));
        await MatchAsync(goldens, "selection replay",
            await ComplimentaryGrantFixture.PostAsync(owner, Providers + "/selection", selection));
        await MatchAsync(goldens, "selection stale", await ComplimentaryGrantFixture.PostAsync(owner, Providers + "/selection",
            selection with { operationKey = Guid.NewGuid() }));
        await MatchAsync(goldens, "selection invalid", await ComplimentaryGrantFixture.PostAsync(owner, Providers + "/selection",
            selection with { operationKey = Guid.NewGuid(), reason = "" }));
        await MatchAsync(goldens, "status after selection", await owner.SendAsync(HttpMethod.Get, Providers));
        await MatchAsync(goldens, "selection recovered", await owner.SendAsync(HttpMethod.Get, $"{Providers}/operations/{key:D}"));
        await MatchAsync(goldens, "selection unknown operation",
            await owner.SendAsync(HttpMethod.Get, $"{Providers}/operations/{Guid.NewGuid():D}"));

        var purchase = await fixture.AcceptedQuoteAsync(1);
        var routing = $"/api/admin/accounts/{purchase.Account:D}/orders/{purchase.Quote.OrderId:D}/payment-routing";
        await MatchAsync(goldens, "routing before an attempt", await owner.SendAsync(HttpMethod.Get, routing));
        await SimulatorPurchaseFixture.StartAsync(purchase.Payer.Client, purchase.Quote, HttpStatusCode.Created);
        await MatchAsync(goldens, "routing with an attempt", await owner.SendAsync(HttpMethod.Get, routing));
    }
}
