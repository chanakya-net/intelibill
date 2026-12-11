using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers for the merchant-delegated account routes, as licensing answers them on the real merchant call:
/// account access, creation and listing; members, invitations and ownership transfers; shop affiliation requests;
/// the published catalogue and change stamps; subscription status; and the shop trial preview and its signed consent
/// delivery. A delegation proof sent a second time is answered as a replay. Recorded in
/// <c>wire-contracts/scenarios/MerchantDelegation.json</c>.
/// </summary>
public sealed class MerchantDelegationContractTests(
    LicensingPostgreSqlFixture database,
    MerchantDelegationContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<MerchantDelegationContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("MerchantDelegation");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    [Fact]
    public async Task Account_member_invitation_and_ownership_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync();
        using var observer = new DelegatedCalls(fixture.Transport);
        var payer = await SignInAsync(fixture.Hosts);
        var invitee = await SignInAsync(fixture.Hosts);
        var successor = await SignInAsync(fixture.Hosts);
        var account = await CreateAccountAsync(observer, payer, Guid.NewGuid(), "account created for members");
        var accounts = $"/api/billing/accounts/{account:D}";

        await StepAsync(observer, "invitation issued", () => payer.Client.PostAsJsonAsync($"{accounts}/invitations",
            new { operationKey = Guid.NewGuid(), expectedOwnerRevision = 1, recipientKind = "email", recipient = invitee.Email }));
        var roster = await StepAsync(observer, "roster", () => payer.Client.GetAsync($"{accounts}/members"));
        var firstMember = roster.Body.GetProperty("members")[0].GetProperty("memberId").GetGuid();
        await StepAsync(observer, "roster after", () => payer.Client.GetAsync($"{accounts}/members?after={firstMember:D}"));
        var inbox = await StepAsync(observer, "invitation inbox", () => invitee.Client.GetAsync("/api/billing/invitations"));
        var invitation = inbox.Body.GetProperty("invitations")[0].GetProperty("invitationId").GetGuid();
        await StepAsync(observer, "invitation inbox after",
            () => invitee.Client.GetAsync($"/api/billing/invitations?after={invitation:D}"));
        await StepAsync(observer, "invitation accepted", () => invitee.Client.PostAsJsonAsync(
            $"/api/billing/invitations/{invitation:D}/accept", new { expectedInvitationRevision = 1 }));
        await StepAsync(observer, "member name edited", () => invitee.Client.PostAsJsonAsync(
            $"{accounts}/members/me/name", new { displayName = "Golden Manager" }));
        await StepAsync(observer, "member lookup", () => payer.Client.PostAsJsonAsync(
            $"{accounts}/members/lookup", new { recipientKind = "email", recipient = invitee.Email }));
        await RemoveManagerAsync(observer, payer, accounts);

        await TransferOwnershipAsync(observer, payer, successor, accounts);
    }

    [Fact]
    public async Task Catalogue_affiliation_status_and_trial_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync();
        using var observer = new DelegatedCalls(fixture.Transport);
        var payer = await SignInAsync(fixture.Hosts);
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var key = Guid.NewGuid();
        var account = await CreateAccountAsync(observer, payer, key, "account created");
        var accounts = $"/api/billing/accounts/{account:D}";
        var created = await StepAsync(observer, "account creation replayed", () => payer.Client.PostAsJsonAsync(
            "/api/billing/accounts", new { operationKey = key, name = "Delegation Golden Payer" }));
        await ReplayAsync(fixture, created, "account creation proof replayed");
        await StepAsync(observer, "accounts listed", () => payer.Client.GetAsync("/api/billing/accounts"));
        await StepAsync(observer, "accounts listed after", () => payer.Client.GetAsync($"/api/billing/accounts?after={account:D}"));
        var access = await StepAsync(observer, "account access", () => payer.Client.GetAsync($"{accounts}/access"));
        await ReplayAsync(fixture, access, "account access proof replayed");

        await ReadCatalogueAsync(fixture, observer, payer, account);
        await AffiliateAsync(observer, payer, owner, accounts);
        // The affiliation is applied at the licensing host's wall-clock time; the trial is accepted after it.
        fixture.Hosts.StatusClock.Now = BillingAccountsFixture.WholeSecondNow().AddSeconds(5);
        await StartTrialAsync(fixture, observer, owner);

        await StepAsync(observer, "shop status", () => owner.Client.GetAsync($"/api/licensing/shops/{owner.ShopId:D}/status"));
        await StepAsync(observer, "account subscriptions", () => payer.Client.GetAsync($"{accounts}/subscriptions"));
        await StepAsync(observer, "account subscriptions after",
            () => payer.Client.GetAsync($"{accounts}/subscriptions?after={LastCursor:D}"));
    }

    /// <summary>A cursor after every identifier, so the page after it is empty whatever identifiers the run drew.</summary>
    private static readonly Guid LastCursor = Guid.Parse("ffffffff-ffff-4fff-bfff-ffffffffffff");

    private Task<EntitlementDeliveryFixture> StartAsync() =>
        EntitlementDeliveryFixture.StartAsync(database, observeDelegation: true,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() });

    private async Task<Guid> CreateAccountAsync(DelegatedCalls observer, Merchant payer, Guid key, string caseName)
    {
        var created = await StepAsync(observer, caseName, () => payer.Client.PostAsJsonAsync(
            "/api/billing/accounts", new { operationKey = key, name = "Delegation Golden Payer" }));
        return created.Body.GetProperty("accountId").GetGuid();
    }

    private async Task RemoveManagerAsync(DelegatedCalls observer, Merchant payer, string accounts)
    {
        var roster = await payer.Client.GetFromJsonAsync<JsonElement>($"{accounts}/members");
        var manager = roster.GetProperty("members").EnumerateArray()
            .Single(member => member.GetProperty("role").GetString() == "Manager")
            .GetProperty("memberId").GetGuid();
        observer.Take();
        await StepAsync(observer, "manager removed", () => payer.Client.PostAsJsonAsync(
            $"{accounts}/members/{manager:D}/remove",
            new { operationKey = Guid.NewGuid(), expectedVersion = 1, reason = "Delegation ended" }));
    }

    private async Task TransferOwnershipAsync(DelegatedCalls observer, Merchant payer, Merchant successor, string accounts)
    {
        var issueKey = Guid.NewGuid();
        await StepAsync(observer, "ownership transfer issued", () => payer.Client.PostAsJsonAsync(
            $"{accounts}/ownership-transfers",
            new
            {
                operationKey = issueKey,
                expectedVersion = 1,
                recipientKind = "email",
                recipient = successor.Email,
                reason = "Responsibility handover",
                confirmTransfer = true,
            }));
        var inbox = await StepAsync(observer, "ownership inbox", () => successor.Client.GetAsync("/api/billing/ownership-transfers"));
        var transfer = inbox.Body.GetProperty("transfers")[0].GetProperty("transferId").GetGuid();
        await StepAsync(observer, "ownership inbox after",
            () => successor.Client.GetAsync($"/api/billing/ownership-transfers?after={transfer:D}"));
        await StepAsync(observer, "ownership preview",
            () => successor.Client.GetAsync($"/api/billing/ownership-transfers/{transfer:D}"));
        var acceptKey = Guid.NewGuid();
        await StepAsync(observer, "ownership accepted", () => successor.Client.PostAsJsonAsync(
            $"/api/billing/ownership-transfers/{transfer:D}/accept",
            new
            {
                operationKey = acceptKey,
                expectedVersion = 1,
                responsibilityPolicyVersion = BillingOwnershipTransfersV1.Policy,
                acceptResponsibility = true,
            }));
        await StepAsync(observer, "ownership issue recovered",
            () => payer.Client.GetAsync($"/api/billing/ownership-transfer-operations/issue/{issueKey:D}"));
        await StepAsync(observer, "ownership acceptance recovered",
            () => successor.Client.GetAsync($"/api/billing/ownership-transfer-operations/accept/{acceptKey:D}"));
    }

    private async Task ReadCatalogueAsync(EntitlementDeliveryFixture fixture, DelegatedCalls observer, Merchant payer,
        Guid account)
    {
        var plans = await StepAsync(observer, "plans", () => payer.Client.GetAsync("/api/billing/plans"));
        var plan = plans.Body.GetProperty("items")[0];
        await StepAsync(observer, "plans after",
            () => payer.Client.GetAsync($"/api/billing/plans?after={plan.GetProperty("planId").GetGuid():D}"));
        await StepAsync(observer, "plan version", () => payer.Client.GetAsync(
            $"/api/billing/plans/versions/{plan.GetProperty("versionId").GetGuid():D}"));
        await MatchStampsAsync(fixture, payer.UserId, null, "catalogue change stamps");
        await MatchStampsAsync(fixture, payer.UserId, account, "account change stamps");
    }

    /// <summary>The merchant reads change stamps over its live hint connection; the stamp proof is signed here instead.</summary>
    private async Task MatchStampsAsync(EntitlementDeliveryFixture fixture, Guid actor, Guid? account, string caseName)
    {
        var issuer = fixture.Hosts.Fixture;
        var path = BillingChangeStampsV1.Path(account);
        var assertion = BillingAccountsFixture.Sign(issuer, actor, BillingChangeStampsV1.Action(account), [], claims =>
        {
            claims["exp"] = issuer.Clock.Now.ToUnixTimeSeconds() + BillingChangeStampsV1.LifetimeSeconds;
            claims["path"] = path;
            if (account is { } id)
            {
                claims["account_id"] = id;
            }
        });
        using var response = await BillingAccountsFixture.SendAsync(fixture.LicensingApi, assertion, path: path);
        await goldens.Store.MatchAsync(caseName, await DelegationAnswers.CaptureAsync(response));
    }

    private async Task AffiliateAsync(DelegatedCalls observer, Merchant payer, Merchant owner, string accounts)
    {
        var requested = await StepAsync(observer, "affiliation requested", () => payer.Client.PostAsJsonAsync(
            $"{accounts}/affiliations",
            new { operationKey = Guid.NewGuid(), shopId = owner.ShopId, withoutCoverage = true, termId = (Guid?)null }));
        var request = requested.Body.GetProperty("requestId").GetGuid();
        await StepAsync(observer, "affiliations listed", () => payer.Client.GetAsync($"{accounts}/affiliations"));
        var consent = $"{accounts}/affiliations/{owner.ShopId:D}/{request:D}/consent";
        await StepAsync(observer, "affiliation read by the shop owner", () => owner.Client.GetAsync(consent));
        Assert.Equal("Granted", await ShopAffiliationTests.DecideAsync(owner.Client, consent, "grant"));
        Assert.Equal("Accepted", await ShopAffiliationTests.DecideAsync(owner.Client, consent, "accept"));
        await using (var scope = owner.Services!.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ShopAffiliationDelivery>().DrainAsync(CancellationToken.None);
        }

        await ShopAffiliationTests.WaitForConsentAsync(owner.Client, consent, "Applied");
        observer.Take();
    }

    private async Task StartTrialAsync(EntitlementDeliveryFixture fixture, DelegatedCalls observer, Merchant owner)
    {
        var path = ShopTrialTests.Path(owner.ShopId);
        await StepAsync(observer, "trial preview", () => owner.Client.GetAsync(path));
        var started = await StepAsync(observer, "trial consent delivered", async () =>
        {
            var post = await owner.Client.PostAsJsonAsync(path, fixture.Trial.Accept());
            await using var scope = owner.Services!.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TrialActivationDelivery>().DrainAsync(CancellationToken.None);
            return post;
        }, delivery: true);
        // The signed consent answer, byte for byte apart from its identifiers.
        var delivery = started.Calls.Single(call => call.Route == "POST " + ShopTrialsV1.DeliveryPath);
        await goldens.Store.MatchAsync("trial consent delivered (exact bytes)", delivery.ExactAnswer);
    }

    /// <summary>Sends a delegated call's exact request again: its single-use proof is answered as a replay.</summary>
    private async Task ReplayAsync(EntitlementDeliveryFixture fixture, DelegatedStep step, string caseName)
    {
        using var request = step.Calls.Single().Request();
        using var response = await fixture.LicensingApi.SendAsync(request);
        await goldens.Store.MatchAsync(caseName, await DelegationAnswers.CaptureAsync(response));
    }

    private Task<DelegatedStep> StepAsync(DelegatedCalls observer, string caseName, Func<Task<HttpResponseMessage>> call,
        bool delivery = false) =>
        observer.StepAsync(goldens.Store, caseName, call, delivery);
}
