using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The merchant's success answers to every signed call licensing makes to it, byte for byte, as licensing's real flows
/// reach them: capacity reservations, capacity reductions, coverage exceptions, coverage transfers, closure
/// validation, notice recipients and entitlement snapshots. Each answer is followed by the merchant's answers to the
/// same request sent again, to the same body under a fresh proof and to the same body under an expired proof.
/// Recorded in <c>wire-contracts/signed/merchant-receiver-successes.json</c>.
/// </summary>
public sealed class MerchantReceiverSuccessTests(LicensingPostgreSqlFixture database, MerchantReceiverSuccessTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<MerchantReceiverSuccessTests.Goldens>
{
    private const string Licensing = "/internal/licensing/v1/";
    private const string Merchant = "/internal/merchant/v1/";

    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Signed { get; } = new("merchant-receiver-successes", "signed");

        public ValueTask DisposeAsync() => Signed.DisposeAsync();
    }

    [Fact]
    public async Task Closure_validation_and_entitlement_snapshot_answer_as_recorded()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() });
        using var answers = new MerchantReceiverAnswers(fixture.Transport);
        var owner = await CreateTradingShopAsync(fixture.Hosts);
        var account = await CreateAccountAsync(owner.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner);
        await fixture.DrainAsync(source: true);
        var proposal = await ShopAccountClosureTests.ProposeAsync(owner, account);
        await ShopAccountClosureTests.ConsentAsync(owner, proposal.GetProperty("id").GetGuid());
        using var confirmed = await ShopAccountClosureTests.ConfirmAccountAsync(owner, account, proposal);
        Assert.True(confirmed.IsSuccessStatusCode, await confirmed.Content.ReadAsStringAsync());

        await MatchAsync(answers, fixture, Licensing + "entitlements");
        await MatchAsync(answers, fixture, Merchant + "closures/validate");
    }

    [Fact]
    public async Task Notice_recipient_authority_answers_as_recorded()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, January31);
        var package = await fixture.PackageAsync(1, ["Notice Recipient Store"]);
        await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(fixture);
        var delivery = fixture.Checkout.Delivery;
        using var answers = new MerchantReceiverAnswers(delivery.Transport);
        await LicenceNoticePlanningTests.RunPlannerPassAsync(fixture.Hosts.Licensing.Services);

        await MatchAsync(answers, delivery, Merchant + "licensing/notice-recipients");
    }

    [Fact]
    public async Task Capacity_reservation_reserve_and_consume_answer_as_recorded()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, January31);
        var delivery = fixture.Checkout.Delivery;
        using var answers = new MerchantReceiverAnswers(delivery.Transport);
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
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        await PayAsync(package, order);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        // The payment queues the consume command; the next round delivers it.
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);

        await MatchAsync(answers, delivery, Licensing + "capacity-reservations/reserve");
        await MatchAsync(answers, delivery, Licensing + "capacity-reservations/consume");
    }

    [Fact]
    public async Task Capacity_reduction_observe_manifest_reserve_and_consume_answer_as_recorded()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, January31);
        var delivery = fixture.Checkout.Delivery;
        var package = await fixture.PackageAsync(3, CapacityReductionTests.ThreeShops);
        var (_, term) = await PurchaseAsync(package, "Month");
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        using var answers = new MerchantReceiverAnswers(delivery.Transport);
        var target = await CapacityReductionTests.PublishReductionPlanAsync(fixture, "single-shop", "Signed Reduction Target", 1,
            membersPerShop: 3, monthlyPricePaise: 6000L);
        fixture.At(February14);
        var preview = await CapacityReductionTests.CreatePreviewAsync(package, term, target, 1, 3, 5, February29);
        var schedule = await CapacityReductionTests.ScheduleAsync(package, term, preview, [package.Shops[0].ShopId]);
        var order = await AcceptAsync(package, await CapacityReductionTests.CreateReductionOrderAsync(package, term, schedule));
        await PayAsync(package, order);
        fixture.At(February29);
        await CapacityReductionTests.DrainReductionAsync(delivery, rounds: 4);

        await MatchAsync(answers, delivery, Merchant + "capacity-reductions/observe");
        await MatchAsync(answers, delivery, Licensing + "capacity-reductions/manifest");
        await MatchAsync(answers, delivery, Licensing + "capacity-reductions/reserve");
        await MatchAsync(answers, delivery, Licensing + "capacity-reductions/consume");
    }

    [Fact]
    public async Task Coverage_exception_prepare_and_consume_answer_as_recorded()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var fixture = await CoverageExceptionTests.StartPermitFixtureAsync(database, key, January31);
        var delivery = fixture.Checkout.Delivery;
        var (package, term) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
        var start = CoverageExceptionTests.EarlyStart;
        var permit = await CoverageExceptionTests.IssueRealPermitAsync(fixture, package.Shops[2], start, deliverObservation: true);
        using var answers = new MerchantReceiverAnswers(delivery.Transport);
        var id = await CoverageExceptionTests.CreateConsentedExceptionAsync(fixture, package, term, start, permit.ValidUntil,
            "CourtesyBridge", permit.ValidUntil);
        var (manager, _) = await fixture.Checkout.Trial.Catalogue.ManagerAsync("signed.consume.manager@example.test");
        using var session = manager;
        await ApproveExceptionAsync(manager, package.Account, id, "Approved for the signed consume golden");
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: true);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: false);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: true);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: false);

        await MatchAsync(answers, delivery, Licensing + "coverage-replacement-exceptions/prepare");
        await MatchAsync(answers, delivery, Licensing + "coverage-replacement-exceptions/consume");
    }

    [Fact]
    public async Task Coverage_exception_abort_answers_as_recorded()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var fixture = await CoverageExceptionTests.StartPermitFixtureAsync(database, key, January31);
        var delivery = fixture.Checkout.Delivery;
        var (package, term) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
        var start = CoverageExceptionTests.EarlyStart;
        using var answers = new MerchantReceiverAnswers(delivery.Transport);
        var id = await CoverageExceptionTests.CreateConsentedExceptionAsync(fixture, package, term, start, start.AddHours(4),
            "CourtesyBridge", null);
        var (manager, _) = await fixture.Checkout.Trial.Catalogue.ManagerAsync("signed.abort.manager@example.test");
        using var session = manager;
        await ApproveExceptionAsync(manager, package.Account, id, "Approved for the signed abort golden");
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: true);
        // The billing owner rotates after the merchant prepared, so licensing aborts the prepared exception.
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO billing_account_members(id,account_id,merchant_user_id,role,status,revision,created_at)
            VALUES(gen_random_uuid(),'{package.Account}','{package.Shops[1].UserId}',2,1,1,now());
            UPDATE billing_account_members SET role=CASE WHEN merchant_user_id='{package.Payer.UserId}' THEN 2 ELSE 1 END
            WHERE account_id='{package.Account}' AND merchant_user_id IN ('{package.Payer.UserId}','{package.Shops[1].UserId}')
            """);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: false);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: true);
        await CoverageExceptionTests.DrainAtAsync(fixture, start, licensing: false);
        Assert.Equal(1L, await fixture.CountAsync("coverage_replacement_exception_approvals",
            $"exception_id='{id}' AND state='Aborted' AND outcome_reason='BillingOwnerChanged'"));

        await MatchAsync(answers, delivery, Licensing + "coverage-replacement-exceptions/abort");
    }

    [Fact]
    public async Task Coverage_transfer_shop_authority_and_apply_answer_as_recorded()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var scenario = await CoverageTransferConsentTests.StartAsync(database, key);
        var delivery = scenario.F.Checkout.Delivery;
        using var answers = new MerchantReceiverAnswers(delivery.Transport);
        await CoverageTransferApprovalTests.ApplyTransferAsync(scenario);

        await MatchAsync(answers, delivery, Licensing + "coverage-transfers/check-shop-authority");
        await MatchAsync(answers, delivery, Licensing + "coverage-transfers/apply");
    }

    private static async Task ApproveExceptionAsync(SessionRefreshCookieBrowser manager, Guid account, Guid id, string note)
    {
        var preview = await CoverageExceptionTests.AdminPreviewAsync(manager, account, id);
        using var approved = await CoverageExceptionTests.AdminApproveAsync(manager, account, id, Guid.NewGuid(), preview, note);
        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
    }

    private Task MatchAsync(MerchantReceiverAnswers answers, EntitlementDeliveryFixture fixture, string path) =>
        answers.MatchAsync(goldens.Signed, fixture.MerchantApi, path);
}
