using System.Net;
using System.Text;
using System.Text.Json;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Licensing's success answers to every signed call the merchant makes to it, byte for byte, as the merchant's real
/// flows reach them: shop registrations, the shop affiliation decision delivery and each merchant event. Each answer is
/// followed by the answer to the same request sent again. Recorded in
/// <c>wire-contracts/signed/licensing-receiver-successes.json</c>; the provider's registered shop search over the
/// delivered registration is recorded in <c>wire-contracts/scenarios/RegisteredShopLookup.json</c>.
/// </summary>
public sealed class SignedReceiverSuccessTests(LicensingPostgreSqlFixture database, SignedReceiverSuccessTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<SignedReceiverSuccessTests.Goldens>
{
    private const string Prefix = "/internal/licensing/v1/";
    private const string Events = Prefix + "merchant-events/";

    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Signed { get; } = new("licensing-receiver-successes", "signed");
        internal ScenarioGoldens Lookup { get; } = new("RegisteredShopLookup");

        public async ValueTask DisposeAsync()
        {
            await Signed.DisposeAsync();
            await Lookup.DisposeAsync();
        }
    }

    [Fact]
    public async Task Registration_affiliation_acknowledgement_and_reconciliation_answer_as_recorded()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, observeDelegation: true);
        using var answers = new SignedReceiverAnswers(fixture.Transport);
        var owner = await CreateTradingShopAsync(fixture.Hosts);
        await DeliverRegistrationsAsync(fixture);
        var shopId = Encoding.UTF8.GetBytes(owner.ShopId.ToString("D"));
        await MatchAsync(answers, fixture, Prefix + "shop-registrations",
            body => body.AsSpan().IndexOf(shopId) >= 0);
        await MatchLookupAsync(fixture, owner);

        var account = await CreateAccountAsync(owner.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner);
        await MatchAsync(answers, fixture, Prefix + "customer/affiliation-decisions");
        await fixture.DrainAsync(source: true);
        await fixture.DrainAsync(source: false);
        await MatchAsync(answers, fixture, Events + "acknowledgement");

        fixture.Hosts.StatusClock.Now += TimeSpan.FromHours(1);
        await fixture.ScanAsync(source: false);
        await fixture.DrainAsync(source: false);
        await MatchAsync(answers, fixture, Events + "reconciliation");
    }

    [Fact]
    public async Task Coverage_slot_consent_answers_as_recorded()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, January31);
        var (package, term) = await SlotAssignmentTests.PrepareAsync(fixture);
        using var answers = new SignedReceiverAnswers(fixture.Checkout.Delivery.Transport);
        await SlotAssignmentTests.AcceptSlotAsync(package, term, package.Shops[2]);
        await fixture.Checkout.Delivery.DrainAsync(false);
        await MatchAsync(answers, fixture.Checkout.Delivery, Events + "coverage-slot-consent");
    }

    [Fact]
    public async Task Coverage_replacement_consent_answers_as_recorded()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, January31);
        var (package, term) = await CoverageReplacementTests.PrepareAsync(fixture);
        using var answers = new SignedReceiverAnswers(fixture.Checkout.Delivery.Transport);
        await CoverageReplacementTests.ConsentAsync(fixture, package, term);
        await MatchAsync(answers, fixture.Checkout.Delivery, Events + "coverage-replacement-consent");
    }

    [Fact]
    public async Task Device_observation_and_coverage_exception_consent_and_receipt_answer_as_recorded()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var fixture = await CoverageExceptionTests.StartPermitFixtureAsync(database, key, January31);
        var delivery = fixture.Checkout.Delivery;
        using var answers = new SignedReceiverAnswers(delivery.Transport);
        var (package, term) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
        var start = CoverageExceptionTests.EarlyStart;
        var permit = await CoverageExceptionTests.IssueRealPermitAsync(fixture, package.Shops[2], start, deliverObservation: true);
        await MatchAsync(answers, delivery, Events + "device-observation");

        var cutover = permit.ValidUntil;
        var id = await CoverageExceptionTests.CreateConsentedExceptionAsync(fixture, package, term, start, cutover,
            "CourtesyBridge", cutover);
        await MatchAsync(answers, delivery, Events + "coverage-replacement-exception-consent");
        var (manager, _) = await fixture.Checkout.Trial.Catalogue.ManagerAsync("receipt.manager@example.test");
        using var session = manager;
        var preview = await CoverageExceptionTests.AdminPreviewAsync(manager, package.Account, id);
        using var approved = await CoverageExceptionTests.AdminApproveAsync(manager, package.Account, id, Guid.NewGuid(),
            preview, "Approved for the signed receipt golden");
        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: true);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: false);
        await MatchAsync(answers, delivery, Events + "coverage-replacement-exception-receipt");
    }

    [Fact]
    public async Task Coverage_transfer_consent_and_receipt_answer_as_recorded()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var scenario = await CoverageTransferConsentTests.StartAsync(database, key);
        var delivery = scenario.F.Checkout.Delivery;
        using var answers = new SignedReceiverAnswers(delivery.Transport);
        await CoverageTransferApprovalTests.ApplyTransferAsync(scenario);
        await MatchAsync(answers, delivery, Events + "coverage-transfer-consent");
        await MatchAsync(answers, delivery, Events + "coverage-transfer-receipt");
    }

    [Fact]
    public async Task Capacity_reservation_receipt_answers_as_recorded()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, January31);
        var package = await fixture.PackageAsync(2, ShopNames);
        var (_, term) = await PurchaseAsync(package, "Month");
        var successor = await RepriceAsync(fixture, package, 18000);
        fixture.At(February14);
        using var quoted = await PostQuoteAsync(package, term, Request(successor, 4, 3, February29));
        quoted.EnsureSuccessStatusCode();
        var quote = await quoted.Content.ReadFromJsonAsync<JsonElement>();
        var path = $"{QuotesPath(package.Account, term)}/{quote.GetProperty("quoteId").GetGuid():D}/order";
        using var converted = await package.Payer.Client.PostAsJsonAsync(path,
            new { operationKey = Guid.NewGuid(), snapshotHash = quote.GetProperty("snapshotHash").GetString() });
        converted.EnsureSuccessStatusCode();
        var order = await AcceptAsync(package, (await converted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
        var delivery = fixture.Checkout.Delivery;
        using var answers = new SignedReceiverAnswers(delivery.Transport);
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        await PayAsync(package, order);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        await MatchAsync(answers, delivery, Events + "capacity-reservation");
    }

    [Fact]
    public async Task Capacity_reduction_receipt_answers_as_recorded()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, January31);
        var package = await fixture.PackageAsync(3, CapacityReductionTests.ThreeShops);
        var (_, term) = await PurchaseAsync(package, "Month");
        var delivery = fixture.Checkout.Delivery;
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        var target = await CapacityReductionTests.PublishReductionPlanAsync(fixture, "single-shop", "Signed Receipt Target", 1,
            membersPerShop: 3, monthlyPricePaise: 6000L);
        fixture.At(February14);
        var preview = await CapacityReductionTests.CreatePreviewAsync(package, term, target, 1, 3, 5, February29);
        var schedule = await CapacityReductionTests.ScheduleAsync(package, term, preview, [package.Shops[0].ShopId]);
        var order = await AcceptAsync(package, await CapacityReductionTests.CreateReductionOrderAsync(package, term, schedule));
        await PayAsync(package, order);
        using var answers = new SignedReceiverAnswers(delivery.Transport);
        fixture.At(February29);
        await CapacityReductionTests.DrainReductionAsync(delivery, rounds: 4);
        await MatchAsync(answers, delivery, Events + "capacity-reduction");
    }

    private Task MatchAsync(SignedReceiverAnswers answers, EntitlementDeliveryFixture fixture, string path,
        Func<byte[], bool>? which = null) =>
        answers.MatchAsync(goldens.Signed, fixture.LicensingApi, path, which);

    private async Task MatchLookupAsync(EntitlementDeliveryFixture fixture, Merchant owner)
    {
        var catalogue = fixture.Trial.Catalogue;
        await catalogue.GrantAsync(AuditHistoryTests.Invitee, "shop-registrations.read");
        using var reader = await catalogue.SignInOperatorAsync(fixture.Trial.CatalogueManagerSeed!);
        var name = await fixture.MerchantScalarAsync($"SELECT name FROM shops WHERE id = '{owner.ShopId:D}'");
        using var search = await reader.SendAsync(HttpMethod.Post, "/api/admin/lookups/registered-shops",
            new { query = name, after = (string?)null }, await CatalogueAdminFixture.ProofAsync(reader));
        await goldens.Lookup.MatchAsync("registered shop found by name", await DelegationAnswers.CaptureAsync(search));
    }

    private static async Task DeliverRegistrationsAsync(EntitlementDeliveryFixture fixture)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await using var scope = fixture.Hosts.Merchant.Services.CreateAsyncScope();
            if (!await scope.ServiceProvider.GetRequiredService<ShopRegistrationDelivery>().DeliverOneAsync(CancellationToken.None))
            {
                return;
            }
        }

        Assert.Fail("The shop registration queue did not drain.");
    }
}
