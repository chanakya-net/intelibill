using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;
using static Intelibill.Licensing.Integration.Tests.CapacityReductionTests;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers for the merchant-delegated subscription change routes, as licensing answers them on the real merchant
/// call: capacity increase quotes and their order, capacity reductions from preview to order, and the scheduled
/// cancellation with its withdrawal. A resolve answers on a schedule that needs no resolution, as reaching one takes a
/// renewal boundary at wall-clock time. Recorded in <c>wire-contracts/scenarios/SubscriptionDelegation.json</c>.
/// </summary>
public sealed class SubscriptionDelegationContractTests(
    LicensingPostgreSqlFixture database,
    SubscriptionDelegationContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<SubscriptionDelegationContractTests.Goldens>
{
    /// <summary>A cursor after every identifier, so the page after it is empty whatever identifiers the run drew.</summary>
    private static readonly Guid LastCursor = Guid.Parse("ffffffff-ffff-4fff-bfff-ffffffffffff");

    private static readonly DateTimeOffset TermStartsAt = Utc("2027-01-31T04:30:00Z");
    private static readonly DateTimeOffset TermEndsAt = Utc("2027-02-28T04:30:00Z");

    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("SubscriptionDelegation");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    [Fact]
    public async Task Capacity_quote_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync(database, January31, observeDelegation: true);
        var package = await fixture.PackageAsync(2, ShopNames);
        var (_, term) = await PurchaseAsync(package, "Month");
        var successor = await RepriceAsync(fixture, package, 18000);
        fixture.At(February14);
        using var observer = new DelegatedCalls(fixture.Checkout.Delivery.Transport);
        var client = package.Payer.Client;
        var quotes = QuotesPath(package.Account, term);

        var quoted = await StepAsync(observer, "capacity quote created",
            () => PostQuoteAsync(package, term, Request(successor, 4, 3, February29)));
        var quote = $"{quotes}/{quoted.Body.GetProperty("quoteId").GetGuid():D}";
        await StepAsync(observer, "capacity quote shops", () => client.GetAsync($"{quote}/shops"));
        await StepAsync(observer, "capacity quote shops after", () => client.GetAsync($"{quote}/shops?after={LastCursor:D}"));
        await StepAsync(observer, "capacity quote ordered", () => client.PostAsJsonAsync($"{quote}/order",
            new { operationKey = Guid.NewGuid(), snapshotHash = quoted.Body.GetProperty("snapshotHash").GetString() }));
    }

    [Fact]
    public async Task Capacity_reduction_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync(database, January31, observeDelegation: true);
        var package = await fixture.PackageAsync(2, ShopNames);
        var (_, term) = await PurchaseAsync(package, "Month");
        var target = await PublishReductionPlanAsync(fixture, "multi-shop", "Dual Branch", 2, 5, 10000L);
        fixture.At(February14);
        using var observer = new DelegatedCalls(fixture.Checkout.Delivery.Transport);
        var client = package.Payer.Client;
        var reductions = ReductionsPath(package.Account, term);

        var previewed = await StepAsync(observer, "reduction previewed",
            () => PostPreviewAsync(package, term, target, 2, 3, 5, February29));
        var preview = previewed.Body.Deserialize<CapacityReductionPreviewV1>(JsonSerializerOptions.Web)!;
        var previewPath = $"{reductions}/previews/{preview.PreviewId:D}/shops";
        await StepAsync(observer, "reduction preview shops", () => client.GetAsync(previewPath));
        await StepAsync(observer, "reduction preview shops after", () => client.GetAsync($"{previewPath}?after={LastCursor:D}"));
        var key = Guid.NewGuid();
        var retained = package.Shops.Select(shop => shop.ShopId).ToArray();
        var scheduled = await StepAsync(observer, "reduction scheduled",
            () => PostScheduleAsync(package, term, preview, retained, key));
        var schedule = scheduled.Body.Deserialize<ScheduledCapacityReductionV1>(JsonSerializerOptions.Web)!;
        await StepAsync(observer, "reduction read", () => client.GetAsync(reductions));
        await StepAsync(observer, "reduction recovered", () => client.GetAsync($"{reductions}/operations/{key:D}"));
        var schedulePath = $"{reductions}/{schedule.ScheduleId:D}";
        await StepAsync(observer, "reduction shops", () => client.GetAsync($"{schedulePath}/shops"));
        await StepAsync(observer, "reduction shops after", () => client.GetAsync($"{schedulePath}/shops?after={LastCursor:D}"));
        await StepAsync(observer, "reduction ordered", () => client.PostAsJsonAsync($"{schedulePath}/order",
            new CreateReductionOrderV1(Guid.NewGuid(), schedule.SnapshotHash)));
        await StepAsync(observer, "reduction resolve without drift", () => PostResolveAsync(package, term, schedule));
    }

    [Fact]
    public async Task Cancellation_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, observeDelegation: true);
        var payer = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var shop = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(payer.Client);
        var term = await SeedTermAsync(fixture.Hosts, account,
            new TermSeed(TermStartsAt, TermEndsAt, AnchorLocal: "2027-01-31 10:00:00"));
        await AffiliateAsync(fixture.Hosts, account, payer.UserId, shop.ShopId, shop.UserId, term, TermStartsAt, TermEndsAt);
        fixture.Hosts.StatusClock.Now = TermEndsAt.AddDays(-7);
        using var observer = new DelegatedCalls(fixture.Transport);
        var path = ScheduledCancellationTests.CancellationPath(account, term);
        var withdrawal = CancellationWithdrawalTests.WithdrawalPath(account, term);

        var preview = await StepAsync(observer, "cancellation read", () => payer.Client.GetAsync(path));
        await StepAsync(observer, "cancellation read after", () => payer.Client.GetAsync($"{path}?after={LastCursor:D}"));
        var key = Guid.NewGuid();
        var scheduled = await StepAsync(observer, "cancellation scheduled",
            () => payer.Client.PostAsJsonAsync(path, ScheduledCancellationTests.Accept(preview.Body, key)));
        await StepAsync(observer, "cancellation recovered", () => payer.Client.GetAsync($"{path}/operations/{key:D}"));
        var withdrawKey = Guid.NewGuid();
        await StepAsync(observer, "cancellation withdrawn", () => payer.Client.PostAsJsonAsync(withdrawal,
            CancellationWithdrawalTests.Withdraw(scheduled.Body.GetProperty("cancellation"), withdrawKey)));
        await StepAsync(observer, "cancellation withdrawal recovered",
            () => payer.Client.GetAsync($"{withdrawal}/operations/{withdrawKey:D}"));
    }

    private Task<DelegatedStep> StepAsync(DelegatedCalls observer, string caseName, Func<Task<HttpResponseMessage>> call) =>
        observer.StepAsync(goldens.Store, caseName, call);
}
