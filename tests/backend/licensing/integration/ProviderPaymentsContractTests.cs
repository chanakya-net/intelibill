using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden success answers for the provider payment, refund and billing document routes, which had only refusals
/// recorded: manual payments, payment confirmations and reviews, provider selection and routing, refund intake and
/// approval, and billing document upload and correction. Each fact also pins the replays, recoveries and the refusals
/// its route writes itself. Recorded in <c>wire-contracts/scenarios/</c> (<c>ManualPayments</c>,
/// <c>PaymentProviders</c>, <c>ProviderRefunds</c> and <c>BillingDocuments</c>).
/// </summary>
public sealed partial class ProviderPaymentsContractTests(
    LicensingPostgreSqlFixture database,
    ProviderPaymentsContractTests.Goldens recorded)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<ProviderPaymentsContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens ManualPayments { get; } = new("ManualPayments");
        internal ScenarioGoldens PaymentProviders { get; } = new("PaymentProviders");
        internal ScenarioGoldens ProviderRefunds { get; } = new("ProviderRefunds");
        internal ScenarioGoldens BillingDocuments { get; } = new("BillingDocuments");

        public async ValueTask DisposeAsync()
        {
            await ManualPayments.DisposeAsync();
            await PaymentProviders.DisposeAsync();
            await ProviderRefunds.DisposeAsync();
            await BillingDocuments.DisposeAsync();
        }
    }

    [Fact]
    public async Task Manual_payment_routes_answer_billing_as_recorded()
    {
        var goldens = recorded.ManualPayments;
        var now = ShopTrialFixture.Start;
        await using var fixture = await SimulatorPurchaseFixture.StartAsync(database,
            new BillingDelegationClock { Now = now }, ManualPaymentTests.Settings);
        var (_, _, _, quote) = await fixture.AcceptedQuoteAsync(1);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture);
        var path = ManualPaymentTests.Path(quote);
        var command = ManualPaymentTests.Receipt(quote, now);

        await MatchAsync(goldens, "manual read", await billing.SendAsync(HttpMethod.Get, path));
        await MatchAsync(goldens, "manual preview", await ComplimentaryGrantFixture.PostAsync(billing, path + "/preview", command));
        var confirmed = await ComplimentaryGrantFixture.PostAsync(billing, path, command);
        var receipt = (await ReadAsync(confirmed)).GetProperty("receiptId").GetGuid();
        await MatchAsync(goldens, "manual confirmed", confirmed);
        await MatchAsync(goldens, "manual replay", await ComplimentaryGrantFixture.PostAsync(billing, path, command));
        await MatchAsync(goldens, "manual recovered",
            await billing.SendAsync(HttpMethod.Get, $"{path}/operations/{command.OperationKey:D}"));
        await MatchAsync(goldens, "manual unknown operation",
            await billing.SendAsync(HttpMethod.Get, $"{path}/operations/{Guid.NewGuid():D}"));
        await MatchAsync(goldens, "manual evidence",
            await billing.SendAsync(HttpMethod.Get, $"{path}/receipts/{receipt:D}/evidence"));
        await MatchAsync(goldens, "manual read after receipt", await billing.SendAsync(HttpMethod.Get, path));

        // Read while the order has one confirmation: two issued at the fixed fixture instant have no stable order.
        await MatchConfirmationsAsync(goldens, billing, quote.AccountId, quote.OrderId);
        // A second receipt for the same order is duplicate funds: it opens a payment review case.
        var duplicate = ManualPaymentTests.Receipt(quote, now);
        await MatchAsync(goldens, "manual duplicate", await ComplimentaryGrantFixture.PostAsync(billing, path, duplicate));
        await MatchReviewsAsync(goldens, billing, quote.AccountId, quote.OrderId);
    }

    private static async Task MatchConfirmationsAsync(ScenarioGoldens goldens, SessionRefreshCookieBrowser billing,
        Guid account, Guid order)
    {
        var path = $"/api/admin/accounts/{account:D}/orders/{order:D}/payment-confirmations";
        var list = await billing.SendAsync(HttpMethod.Get, path);
        var first = (await ReadAsync(list))[0].GetProperty("confirmationId").GetGuid();
        await MatchAsync(goldens, "confirmations", list);
        await MatchAsync(goldens, "confirmations after query", await billing.SendAsync(HttpMethod.Get, $"{path}?after={first:D}"));
        await MatchAsync(goldens, "confirmations after path", await billing.SendAsync(HttpMethod.Get, $"{path}/after/{first:D}"));
        await MatchAsync(goldens, "confirmation document",
            await billing.SendAsync(HttpMethod.Get, $"{path}/{first:D}/document"));
        await MatchAsync(goldens, "confirmation document unknown",
            await billing.SendAsync(HttpMethod.Get, $"{path}/{Guid.NewGuid():D}/document"));
    }

    private static async Task MatchReviewsAsync(ScenarioGoldens goldens, SessionRefreshCookieBrowser billing,
        Guid account, Guid order)
    {
        var path = $"/api/admin/accounts/{account:D}/payment-reviews";
        var list = await billing.SendAsync(HttpMethod.Get, path);
        var review = (await ReadAsync(list))[0].GetProperty("caseId").GetGuid();
        await MatchAsync(goldens, "reviews", list);
        await MatchAsync(goldens, "reviews of the order", await billing.SendAsync(HttpMethod.Get, $"{path}?order={order:D}"));
        await MatchAsync(goldens, "reviews after the case", await billing.SendAsync(HttpMethod.Get, $"{path}?after={review:D}"));
        await MatchAsync(goldens, "review detail", await billing.SendAsync(HttpMethod.Get, $"{path}/{review:D}"));
        var command = new
        {
            operationKey = Guid.NewGuid(),
            expectedVersion = 0L,
            action = "ReferForRefundReview",
            reason = "Duplicate fixture statement credit",
            evidence = "STATEMENT-REFERENCE",
        };
        var decisions = $"{path}/{review:D}/decisions";
        await MatchAsync(goldens, "review decided", await ComplimentaryGrantFixture.PostAsync(billing, decisions, command));
        await MatchAsync(goldens, "review decision replay", await ComplimentaryGrantFixture.PostAsync(billing, decisions, command));
        await MatchAsync(goldens, "review decision stale",
            await ComplimentaryGrantFixture.PostAsync(billing, decisions, command with { operationKey = Guid.NewGuid() }));
        await MatchAsync(goldens, "review detail after decision", await billing.SendAsync(HttpMethod.Get, $"{path}/{review:D}"));
        await MatchAsync(goldens, "review decision recovered",
            await billing.SendAsync(HttpMethod.Get, $"{path}/{review:D}/operations/{command.operationKey:D}"));
        await MatchAsync(goldens, "review decision unknown operation",
            await billing.SendAsync(HttpMethod.Get, $"{path}/{review:D}/operations/{Guid.NewGuid():D}"));
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body);
    }

    /// <summary>
    /// Records one answer. Readable references, bank references and digests are fresh per run wherever they appear (the
    /// JSON body, a download's text or its file name), so they are replaced with placeholders after the JSON body's own.
    /// </summary>
    private static async Task MatchAsync(ScenarioGoldens goldens, string caseName, HttpResponseMessage response)
    {
        using (response)
        {
            var snapshot = await AdministrationAnswers.CaptureAsync(response);
            await goldens.MatchAsync(caseName, (JsonObject)Scrub(snapshot)!);
        }
    }

    internal static JsonNode? Scrub(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj.ToArray())
                {
                    obj[name] = Scrub(value?.DeepClone());
                }

                return obj;
            case JsonArray array:
                for (var index = 0; index < array.Count; index++)
                {
                    array[index] = Scrub(array[index]?.DeepClone());
                }

                return array;
            case JsonValue value when value.TryGetValue<string>(out var text):
                return JsonValue.Create(ScrubText(text));
            default:
                return node;
        }
    }

    private static string ScrubText(string text)
    {
        var references = Reference().Replace(text, match => match.Groups["kind"].Value + "-{reference}");
        var banks = BankReference().Replace(references, "BANK-{reference}");
        return Digest().Replace(banks, "{digest}");
    }

    [GeneratedRegex("(?<![A-Z])(?<kind>[A-Z]{3})-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}")]
    private static partial Regex Reference();

    [GeneratedRegex("BANK-[0-9A-Fa-f]{32}")]
    private static partial Regex BankReference();

    [GeneratedRegex("(?<![0-9a-f])[0-9a-f]{64}(?![0-9a-f])")]
    private static partial Regex Digest();
}
