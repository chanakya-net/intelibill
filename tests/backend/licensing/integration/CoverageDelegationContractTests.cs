using System.Net.Http.Json;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;
using static Intelibill.Licensing.Integration.Tests.CoverageTransferConsentTests;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers for the merchant-delegated coverage routes, as licensing answers them on the real merchant call: unused
/// slot assignments, coverage replacements, early replacement exceptions and coverage transfers with their consents. Each
/// group's read and its page, request, recovery and the shop owner's read. Recorded in
/// <c>wire-contracts/scenarios/CoverageDelegation.json</c>.
/// </summary>
public sealed class CoverageDelegationContractTests(
    LicensingPostgreSqlFixture database,
    CoverageDelegationContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<CoverageDelegationContractTests.Goldens>
{
    private const string SourcePurpose = "source-billing-owner";

    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("CoverageDelegation");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    [Fact]
    public async Task Slot_assignment_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync(database, January31, observeDelegation: true);
        var (p, term) = await SlotAssignmentTests.PrepareAsync(fixture);
        using var observer = new DelegatedCalls(fixture.Checkout.Delivery.Transport);
        var path = SlotAssignmentTests.Slots(p, term);
        var target = p.Shops[2];
        var key = Guid.NewGuid();

        await StepAsync(observer, "slots read", () => p.Payer.Client.GetAsync(path));
        await StepAsync(observer, "slots read page 2", () => p.Payer.Client.GetAsync(path + "?page=2"));
        var requested = await StepAsync(observer, "slot requested",
            () => p.Payer.Client.PostAsJsonAsync(path, SlotAssignmentTests.Request(target.ShopId, key)));
        var assignment = requested.Body.GetProperty("assignmentId").GetGuid();
        await StepAsync(observer, "slot request recovered", () => p.Payer.Client.GetAsync($"{path}/operations/{key:D}"));
        await StepAsync(observer, "slot read by the shop owner",
            () => target.Client.GetAsync(SlotAssignmentTests.Consent(p, target.ShopId, assignment)));
    }

    [Fact]
    public async Task Coverage_replacement_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync(database, January31, observeDelegation: true);
        var (p, term) = await CoverageReplacementTests.PrepareAsync(fixture);
        using var observer = new DelegatedCalls(fixture.Checkout.Delivery.Transport);
        var path = CoverageReplacementTests.PathFor(p, term);
        var incoming = p.Shops[3];
        var key = Guid.NewGuid();

        await StepAsync(observer, "replacements read", () => p.Payer.Client.GetAsync(path));
        await StepAsync(observer, "replacements read page 2", () => p.Payer.Client.GetAsync(path + "?page=2"));
        var scheduled = await StepAsync(observer, "replacement scheduled",
            () => p.Payer.Client.PostAsJsonAsync(path, CoverageReplacementTests.Request(p, key)));
        var replacement = scheduled.Body.GetProperty("replacementId").GetGuid();
        await StepAsync(observer, "replacement recovered", () => p.Payer.Client.GetAsync($"{path}/operations/{key:D}"));
        await StepAsync(observer, "replacement read by the incoming shop owner", () => incoming.Client.GetAsync(
            $"/api/billing/accounts/{p.Account}/coverage-replacements/{incoming.ShopId}/{replacement}/consent"));
    }

    [Fact]
    public async Task Coverage_replacement_exception_routes_answer_the_merchant_as_recorded()
    {
        using var rsa = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var fixture = await CoverageExceptionTests.StartPermitFixtureAsync(database, rsa, January31,
            observeDelegation: true);
        var (p, term) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
        using var observer = new DelegatedCalls(fixture.Checkout.Delivery.Transport);
        var path = CoverageExceptionTests.PathFor(p, term);
        var outgoing = p.Shops[2];
        var key = Guid.NewGuid();
        var earlyStart = CoverageExceptionTests.EarlyStart;

        await StepAsync(observer, "exceptions read", () => p.Payer.Client.GetAsync(path));
        await StepAsync(observer, "exceptions read page 2", () => p.Payer.Client.GetAsync(path + "?page=2"));
        var requested = await StepAsync(observer, "exception requested", () => p.Payer.Client.PostAsJsonAsync(path,
            CoverageExceptionTests.BuildRequest(p, key, earlyStart, earlyStart.AddHours(4), "CourtesyBridge", null)));
        var exception = requested.Body.GetProperty("exceptionId").GetGuid();
        await StepAsync(observer, "exception recovered", () => p.Payer.Client.GetAsync($"{path}/operations/{key:D}"));
        await StepAsync(observer, "exception read by the outgoing shop owner", () => outgoing.Client.GetAsync(
            CoverageExceptionTests.OwnerConsentPath(p, outgoing.ShopId, exception)));
    }

    [Fact]
    public async Task Coverage_transfer_routes_answer_the_merchant_as_recorded()
    {
        using var rsa = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var s = await CoverageTransferConsentTests.StartAsync(database, rsa, observeDelegation: true);
        using var observer = new DelegatedCalls(s.F.Checkout.Delivery.Transport);
        var source = s.Source.Payer.Client;
        var path = RequestPath(s.Source.Account, s.Term);
        var key = Guid.NewGuid();

        var preview = await StepAsync(observer, "transfer previewed", () => source.PostAsJsonAsync(path + "/preview", s.PreviewBody()));
        var requested = await StepAsync(observer, "transfer requested",
            () => source.PostAsJsonAsync(path, RequestBody(preview.Body, key)));
        var transfer = requested.Body.GetProperty("transferId").GetGuid();
        await StepAsync(observer, "transfer request recovered", () => source.GetAsync($"{path}/operations/{key:D}"));
        await StepAsync(observer, "transfers listed",
            () => source.GetAsync($"/api/billing/accounts/{s.Source.Account}/coverage-transfers"));
        var shown = await StepAsync(observer, "transfer read", () => source.GetAsync(TransferPath(s.Source.Account, transfer)));
        var consent = ConsentPath(s.Source.Account, transfer, SourcePurpose);
        var decision = Guid.NewGuid();
        await StepAsync(observer, "transfer consent accepted", () => DecideAsync(source, consent, "accept", shown.Body, decision));
        await StepAsync(observer, "transfer consent recovered", () => source.GetAsync($"{consent}/operations/{decision:D}"));
        await StepAsync(observer, "transfer read by the shop owner",
            () => s.North.Client.GetAsync(ShopConsentPath(s.Source.Account, s.North.ShopId, transfer)));
    }

    private Task<DelegatedStep> StepAsync(DelegatedCalls observer, string caseName, Func<Task<HttpResponseMessage>> call) =>
        observer.StepAsync(goldens.Store, caseName, call);
}
