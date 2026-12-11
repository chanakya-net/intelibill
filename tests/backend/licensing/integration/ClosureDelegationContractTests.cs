using System.Globalization;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers for the merchant-delegated closure routes, as licensing answers them on the real merchant call: a
/// shop closure and the owner's reopening request, and an account closure from proposal through each owner's notice to
/// confirmation. Recorded in <c>wire-contracts/scenarios/ClosureDelegation.json</c>.
/// </summary>
public sealed class ClosureDelegationContractTests(
    LicensingPostgreSqlFixture database,
    ClosureDelegationContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<ClosureDelegationContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("ClosureDelegation");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    [Fact]
    public async Task Shop_closure_and_reopening_request_routes_answer_the_merchant_as_recorded()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock,
            observeDelegation: true);
        var owner = await CreateTradingShopAsync(fixture.Hosts);
        var account = await CreateAccountAsync(owner.Client);
        var anchor = FirstOfMonth(clock.Now);
        var term = await SeedTermAsync(fixture.Hosts, account, new TermSeed(anchor.ToUniversalTime(),
            anchor.AddMonths(1).ToUniversalTime(), AnchorLocal: anchor.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner, term);
        await fixture.DrainAsync(source: true);
        using var observer = new DelegatedCalls(fixture.Transport);
        var shop = $"/api/licensing/shops/{owner.ShopId:D}";

        var review = await owner.Client.GetFromJsonAsync<JsonElement>(shop + "/closure-preview");
        await StepAsync(observer, "shop closed", () => owner.Client.PostAsJsonAsync(shop + "/closure",
            new ShopClosureConfirmationV1(Guid.NewGuid(), review.GetProperty("closureVersion").GetInt64(),
                review.GetProperty("ownerVersion").GetInt64(), review.GetProperty("workDigest").GetString()!, true, true,
                "NoFinancialChange")));
        // The owner's consent must come after the closure was saved, on the licensing clock.
        if (owner.DelegationClock is { } delegation)
        {
            delegation.Now = delegation.Now.AddSeconds(1);
        }

        var requests = await StepAsync(observer, "reopening requests listed", () => owner.Client.GetAsync(shop + "/reopening-requests"));
        var closure = requests.Body[0].GetProperty("closureId").GetGuid();
        await StepAsync(observer, "reopening consent recorded", () => owner.Client.PostAsJsonAsync(
            $"{shop}/reopening-requests/{closure:D}",
            new { operationKey = Guid.NewGuid(), displayName = "Billing Fixture", confirmed = true }));
    }

    [Fact]
    public async Task Account_closure_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() }, observeDelegation: true);
        var payer = await CreateTradingShopAsync(fixture.Hosts);
        var account = await CreateAccountAsync(payer.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, payer, payer);
        await fixture.DrainAsync(source: true);
        using var observer = new DelegatedCalls(fixture.Transport);
        var path = $"/api/billing/accounts/{account:D}/closures";
        var shop = $"/api/licensing/shops/{payer.ShopId:D}";

        await StepAsync(observer, "account closure read without a proposal", () => payer.Client.GetAsync(path));
        var proposed = await StepAsync(observer, "account closure proposed", () => payer.Client.PostAsJsonAsync(path,
            new { operationKey = Guid.NewGuid(), financialTreatment = "NoFinancialChange" }));
        var proposal = proposed.Body.GetProperty("id").GetGuid();
        await StepAsync(observer, "account closure read", () => payer.Client.GetAsync(path));
        await StepAsync(observer, "account closure read by the shop owner", () => payer.Client.GetAsync(shop + "/account-closure"));
        var review = await payer.Client.GetFromJsonAsync<JsonElement>(shop + "/closure-preview");
        await StepAsync(observer, "account closure notice recorded", () => payer.Client.PostAsJsonAsync(
            $"{shop}/account-closure/{proposal:D}", new
            {
                operationKey = Guid.NewGuid(),
                expectedVersion = review.GetProperty("closureVersion").GetInt64(),
                ownerVersion = review.GetProperty("ownerVersion").GetInt64(),
                workDigest = review.GetProperty("workDigest").GetString(),
                reviewedKnownWork = true,
                consideredDeviceQueues = true,
                financialTreatment = "NoFinancialChange",
            }));
        await StepAsync(observer, "account closure confirmed", () => payer.Client.PostAsJsonAsync($"{path}/{proposal:D}/confirm",
            new { operationKey = Guid.NewGuid(), scopeDigest = proposed.Body.GetProperty("scopeDigest").GetString(), confirmed = true }));
    }

    private static DateTimeOffset FirstOfMonth(DateTimeOffset at)
    {
        var local = at.ToOffset(TimeSpan.FromHours(5.5));
        return new(local.Year, local.Month, 1, 0, 0, 0, local.Offset);
    }

    private Task<DelegatedStep> StepAsync(DelegatedCalls observer, string caseName, Func<Task<HttpResponseMessage>> call) =>
        observer.StepAsync(goldens.Store, caseName, call);
}
