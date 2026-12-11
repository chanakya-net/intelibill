using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden success answers for the licence notice routes, as licensing answers them: the merchant's delegated shop and
/// account notice reads, the billing contact list, approval, holder consent and both revocations, and the provider
/// notification preview. The delegated answers are captured on the real merchant-to-licensing call. Recorded in
/// <c>wire-contracts/scenarios/LicenseNotice.json</c>.
/// </summary>
public sealed class LicenseNoticeContractTests(LicensingPostgreSqlFixture database, LicenseNoticeContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<LicenseNoticeContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("LicenseNotice");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    [Fact]
    public async Task Notice_routes_answer_each_caller_as_recorded()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, observeDelegation: true,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() });
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        var observed = new List<JsonObject>();
        async Task ObserveAsync(HttpRequestMessage request, HttpResponseMessage response, CancellationToken ct)
        {
            if (request.RequestUri?.AbsolutePath.Contains("/notice", StringComparison.Ordinal) != true)
            {
                return;
            }

            await response.Content.LoadIntoBufferAsync(ct);
            observed.Add(await AdministrationAnswers.CaptureAsync(response));
        }
        fixture.Transport.ResponseObserved += ObserveAsync;

        var accounts = $"/api/billing/accounts/{account:D}";
        await MatchAsync(observed, "shop notices", () => owner.Client.GetAsync($"/api/licensing/shops/{owner.ShopId:D}/notices"));
        await MatchAsync(observed, "account notices", () => owner.Client.GetAsync($"{accounts}/notices"));
        await MatchAsync(observed, "account notices after",
            () => owner.Client.GetAsync($"{accounts}/notices?after={Guid.NewGuid():D}"));
        var contact = await SignInAsync(fixture.Hosts);
        var approved = await MatchAsync(observed, "contact approved", () => owner.Client.PostAsJsonAsync(
            $"{accounts}/notice-contacts", new ApproveBillingContactRequestV1(Guid.NewGuid(), contact.UserId, contact.Email, "hi-IN")));
        var contactId = approved.GetProperty("contactId").GetGuid();
        await MatchAsync(observed, "contacts listed", () => owner.Client.GetAsync($"{accounts}/notice-contacts"));
        await MatchAsync(observed, "contacts listed after",
            () => owner.Client.GetAsync($"{accounts}/notice-contacts?after={contactId:D}"));
        await MatchAsync(observed, "contact consent", () => contact.Client.PostAsJsonAsync(
            $"/api/billing/notice-contacts/{contactId:D}/consent",
            new ConfirmBillingContactConsentRequestV1(Guid.NewGuid(), contact.Email, null, OptedIn: true, "hi-IN")));
        await MatchAsync(observed, "contact revoked by holder", () => contact.Client.PostAsJsonAsync(
            $"/api/billing/notice-contacts/{contactId:D}/revoke", new RevokeBillingContactRequestV1(Guid.NewGuid())));
        var second = await MatchAsync(observed, "second contact approved", () => owner.Client.PostAsJsonAsync(
            $"{accounts}/notice-contacts",
            new ApproveBillingContactRequestV1(Guid.NewGuid(), null, BillingAccountsFixture.UniqueEmail(), "ta-IN")));
        await MatchAsync(observed, "contact revoked by owner", () => owner.Client.PostAsJsonAsync(
            $"{accounts}/notice-contacts/{second.GetProperty("contactId").GetGuid():D}/revoke",
            new RevokeBillingContactRequestV1(Guid.NewGuid())));
        fixture.Transport.ResponseObserved -= ObserveAsync;

        await MatchProviderPreviewAsync(fixture, account);
    }

    private async Task MatchProviderPreviewAsync(EntitlementDeliveryFixture fixture, Guid account)
    {
        AccessAttentionTests.AlignCredentialClock(fixture);
        using var platform = await AccessTimelineTests.SignInPlatformAsync(fixture);
        using var support = await AccessTimelineTests.SignInRoleAsync(fixture, platform, "support", "notice-golden-support@example.test");
        var path = $"/api/admin/accounts/{account:D}/notifications";
        using var preview = await support.SendAsync(HttpMethod.Get, path);
        await AdministrationAnswers.MatchAsync(goldens.Store, "provider preview", preview);
        using var after = await support.SendAsync(HttpMethod.Get, $"{path}?after={Guid.NewGuid():D}");
        await AdministrationAnswers.MatchAsync(goldens.Store, "provider preview after", after);
    }

    /// <summary>Matches licensing's own answer to the one delegated call the merchant action made, and returns its body.</summary>
    private async Task<JsonElement> MatchAsync(List<JsonObject> observed, string caseName, Func<Task<HttpResponseMessage>> call)
    {
        observed.Clear();
        using var response = await call();
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(observed.Count == 1, $"{caseName}: {(int)response.StatusCode} {body}");
        await goldens.Store.MatchAsync(caseName, observed[0]);
        return body.Length == 0 ? default : JsonElement.Parse(body);
    }
}
