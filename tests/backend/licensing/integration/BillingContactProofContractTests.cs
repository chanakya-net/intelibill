using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The standalone billing contact proof page and its confirmation, as the holder's browser observes them: the page in
/// a chosen language, a confirmation from another origin, a body that is not JSON, too long or without a proof, a
/// proof that does not match, the confirmation and its replay. Recorded in
/// <c>wire-contracts/scenarios/BillingContactProof.json</c>.
/// </summary>
public sealed partial class BillingContactProofContractTests(LicensingPostgreSqlFixture database, MailpitFixture mailpit)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<MailpitFixture>
{
    private const string Origin = "http://localhost:5081";
    private const string Path = Origin + "/billing-contact/verify";

    [Fact]
    public async Task Proof_page_and_confirmation_answer_the_holder_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("BillingContactProof");
        var clock = new BillingDelegationClock { Now = ShopTrialFixture.Start };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, licensingExtras: mailpit.BillingSettings(),
            businessClock: clock);
        var owner = await SignInAsync(fixture.Hosts);
        var account = await CreateAccountAsync(owner.Client);
        var address = BillingAccountsFixture.UniqueEmail();
        using var approved = await owner.Client.PostAsJsonAsync($"/api/billing/accounts/{account:D}/notice-contacts",
            new ApproveBillingContactRequestV1(Guid.NewGuid(), null, address, "ta-IN"));
        var contact = (await approved.Content.ReadFromJsonAsync<BillingContactV1>())!;
        var proof = await mailpit.ReadProofAsync(fixture.Hosts.Licensing.Services, address, contact.ContactId);
        var api = fixture.LicensingApi;
        var confirmation = new
        {
            accountId = account,
            contactId = contact.ContactId,
            operationKey = Guid.NewGuid(),
            verifiedEmail = address,
            proofToken = proof,
            optedIn = false,
            locale = "ta-IN",
        };

        await MatchAsync(goldens, "page", await api.GetAsync(Path + "?lang=ta-IN"));
        await MatchAsync(goldens, "page without a language", await api.GetAsync(Path));
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        await MatchAsync(goldens, "other origin", await ConfirmAsync(api, JsonContent.Create(confirmation), "https://wrong.example.test"));
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        await MatchAsync(goldens, "not json", await ConfirmAsync(api, new StringContent("{}", Encoding.UTF8, "text/plain")));
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        await MatchAsync(goldens, "too long", await ConfirmAsync(api, Json(new string(' ', 2049))));
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        await MatchAsync(goldens, "malformed", await ConfirmAsync(api, Json("{\"accountId\":")));
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        await MatchAsync(goldens, "without a proof", await ConfirmAsync(api, JsonContent.Create(confirmation with { proofToken = "" })));
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        await MatchAsync(goldens, "wrong email", await ConfirmAsync(api,
            JsonContent.Create(confirmation with { verifiedEmail = BillingAccountsFixture.UniqueEmail() })));
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        await MatchAsync(goldens, "confirmed", await ConfirmAsync(api, JsonContent.Create(confirmation)));
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        await MatchAsync(goldens, "confirmation replay", await ConfirmAsync(api, JsonContent.Create(confirmation)));
#pragma warning restore CA2000
    }

    private static async Task<HttpResponseMessage> ConfirmAsync(HttpClient api, HttpContent content, string origin = Origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = content };
        request.Headers.Add("Origin", origin);
        return await api.SendAsync(request);
    }

    private static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");

    /// <summary>The page's script nonce is fresh per answer; its presence and place in the page and the policy are the contract.</summary>
    private static async Task MatchAsync(ScenarioGoldens goldens, string caseName, HttpResponseMessage response)
    {
        using (response)
        {
            await goldens.MatchAsync(caseName, (JsonObject)ScrubNonce(await WireResponseSnapshot.CaptureAsync(response))!);
        }
    }

    private static JsonNode? ScrubNonce(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj.ToArray())
                {
                    obj[name] = ScrubNonce(value?.DeepClone());
                }

                return obj;
            case JsonValue value when value.TryGetValue<string>(out var text):
                return JsonValue.Create(Nonce().Replace(text, "{nonce}"));
            default:
                return node;
        }
    }

    [GeneratedRegex("(?<=nonce-|nonce=\")[A-Za-z0-9+/=]{20,}")]
    private static partial Regex Nonce();
}
