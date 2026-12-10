using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers for the merchant-delegated checkout, payment, refund request and billing document routes, as
/// licensing answers them on the real merchant call: a quote from creation to acceptance and its recoveries, a
/// simulator payment from start to verification with its confirmations, a refund request, and the invoice list and
/// download. Each step also pins the replays its route answers. Recorded in
/// <c>wire-contracts/scenarios/CustomerPayments.json</c>.
/// </summary>
public sealed partial class CustomerPaymentsContractTests(
    LicensingPostgreSqlFixture database,
    CustomerPaymentsContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<CustomerPaymentsContractTests.Goldens>
{
    /// <summary>A cursor after every identifier, so the page after it is empty whatever identifiers the run drew.</summary>
    private static readonly Guid LastCursor = Guid.Parse("ffffffff-ffff-4fff-bfff-ffffffffffff");

    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("CustomerPayments");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    [Fact]
    public async Task Checkout_payment_and_refund_routes_answer_the_merchant_as_recorded()
    {
        await using var fixture = await StartAsync();
        var payer = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(payer.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, payer, payer);
        await fixture.Delivery.DrainAsync(source: true);
        await fixture.Delivery.DrainAsync(source: false);
        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Trial);
        using var observer = new DelegatedCalls(fixture.Delivery.Transport);

        var quote = await QuoteAsync(observer, payer.Client, account, plan, payer.ShopId);
        var confirmation = await PayAsync(observer, payer.Client, quote);
        await RequestRefundAsync(observer, payer.Client, quote, confirmation);
    }

    private async Task<CheckoutQuoteV1> QuoteAsync(DelegatedCalls observer, HttpClient client, Guid account, Guid plan,
        Guid shop)
    {
        var orders = CheckoutQuoteTests.OrdersPath(account);
        var create = new CreateCheckoutQuoteV1(Guid.NewGuid(), plan, "Month", [shop], 0, 1);
        var created = await StepAsync(observer, "quote created", () => client.PostAsJsonAsync(orders, create));
        await StepAsync(observer, "quote create replay", () => client.PostAsJsonAsync(orders, create));
        var quote = created.Body.Deserialize<CheckoutQuoteV1>(JsonSerializerOptions.Web)!;
        var order = $"{orders}/{quote.OrderId:D}";
        await StepAsync(observer, "quote detail", () => client.GetAsync(order));
        await StepAsync(observer, "quote create recovered",
            () => client.GetAsync($"{orders}/operations/create/{create.OperationKey:D}"));
        await StepAsync(observer, "eligible shops", () => client.GetAsync($"{orders}/eligible-shops"));
        await StepAsync(observer, "eligible shops after", () => client.GetAsync($"{orders}/eligible-shops?after={LastCursor:D}"));
        await StepAsync(observer, "order shops", () => client.GetAsync($"{order}/shops"));
        await StepAsync(observer, "order shops after", () => client.GetAsync($"{order}/shops?after={LastCursor:D}"));
        var accept = CheckoutQuoteTests.Accept(quote);
        var accepted = await StepAsync(observer, "quote accepted",
            () => client.PostAsJsonAsync(CheckoutQuoteTests.AcceptPath(quote), accept));
        await StepAsync(observer, "quote accept recovered",
            () => client.GetAsync($"{orders}/operations/accept/{accept.OperationKey:D}"));
        return accepted.Body.Deserialize<CheckoutQuoteV1>(JsonSerializerOptions.Web)!;
    }

    private async Task<Guid> PayAsync(DelegatedCalls observer, HttpClient client, CheckoutQuoteV1 quote)
    {
        var payment = SimulatorPurchaseFixture.PaymentPath(quote);
        await StepAsync(observer, "payment before start", () => client.GetAsync(payment));
        var start = SimulatorPurchaseFixture.Start(quote);
        var started = await StepAsync(observer, "payment started",
            () => client.PostAsJsonAsync(SimulatorPurchaseFixture.AttemptsPath(quote), start));
        await StepAsync(observer, "payment start replay",
            () => client.PostAsJsonAsync(SimulatorPurchaseFixture.AttemptsPath(quote), start));
        var attempt = started.Body.GetProperty("attemptId").GetGuid();
        await StepAsync(observer, "payment captured", () => client.PostAsJsonAsync(
            SimulatorPurchaseFixture.CapturePath(quote, attempt), new { outcome = "Captured" }));
        await StepAsync(observer, "payment verified", () => client.PostAsJsonAsync(
            SimulatorPurchaseFixture.VerifyPath(quote, attempt), new { launcherOutcome = (string?)null }));
        await StepAsync(observer, "payment after verification", () => client.GetAsync(payment));
        var confirmations = await StepAsync(observer, "confirmations", () => client.GetAsync($"{payment}/confirmations"));
        var confirmation = confirmations.Body[0].GetProperty("confirmationId").GetGuid();
        await StepAsync(observer, "confirmations after",
            () => client.GetAsync($"{payment}/confirmations/after/{confirmation:D}"));
        await StepAsync(observer, "confirmation document",
            () => client.GetAsync($"{payment}/confirmations/{confirmation:D}/document"));
        return confirmation;
    }

    private async Task RequestRefundAsync(DelegatedCalls observer, HttpClient client, CheckoutQuoteV1 quote, Guid confirmation)
    {
        var refunds = RefundRequestTests.RefundsPath(quote.AccountId);
        var body = RefundRequestTests.RequestBody(quote.OrderId, confirmation, 4500L, "Duplicate shop setup before go-live");
        await StepAsync(observer, "refund requested", () => client.PostAsJsonAsync(refunds, body));
        await StepAsync(observer, "refund request replay", () => client.PostAsJsonAsync(refunds, body));
        await StepAsync(observer, "refund requests", () => client.GetAsync(refunds));
        await StepAsync(observer, "refund requests after", () => client.GetAsync($"{refunds}?after={LastCursor:D}"));
    }

    private Task<SimulatorPurchaseFixture> StartAsync() =>
        SimulatorPurchaseFixture.StartAsync(database, new BillingDelegationClock { Now = InvoiceAttachmentTests.Instant },
            ManualPaymentTests.Settings, observeDelegation: true);

    private Task<DelegatedStep> StepAsync(DelegatedCalls observer, string caseName, Func<Task<HttpResponseMessage>> call) =>
        observer.StepAsync(goldens.Store, caseName, call, scrub: Scrub);

    /// <summary>
    /// Readable references, digests and the simulator's provider references are fresh per run, in a download's text and
    /// file name too.
    /// </summary>
    private static JsonObject Scrub(JsonObject answer)
    {
        var scrubbed = ProviderPaymentsContractTests.Scrub(answer)!.ToJsonString();
        return JsonNode.Parse(SimulatorReference().Replace(scrubbed, "dev_${kind}_{reference}"))!.AsObject();
    }

    [GeneratedRegex("dev_(?<kind>order|pay)_[0-9a-f]{24}")]
    private static partial Regex SimulatorReference();
}
