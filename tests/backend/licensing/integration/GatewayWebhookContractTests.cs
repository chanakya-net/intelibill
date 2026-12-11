using System.Net.Http.Headers;
using System.Text;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The gateway webhook's every answer as the provider observes it: a stored and a duplicate delivery, a forged
/// signature, an unknown provider, a body over the 64 KiB limit with and without a length, and storage that is
/// unavailable. Each answer has no body and only <c>Cache-Control: no-store</c>. Recorded in
/// <c>wire-contracts/scenarios/GatewayWebhooks.json</c>.
/// </summary>
public sealed class GatewayWebhookContractTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Path = "/api/payments/webhooks/razorpay";
    private const string Receive =
        "public.receive_gateway_inbox_event(uuid,text,text,text,text,text,text,text,text,bytea,bytea,timestamptz)";

    [Fact]
    public async Task Webhook_answers_the_provider_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("GatewayWebhooks");
        await using var rig = await RazorpayCheckoutTests.Rig.StartAsync(database, extraSettings: new Dictionary<string, string?>
        {
            ["Payments:Razorpay:WebhookSecret"] = PaymentWebhooksTests.Secret,
            ["Payments:Razorpay:WebhookAccountId"] = PaymentWebhooksTests.Account,
        });
        await rig.StartAttemptAsync();
        using var client = rig.Fixture.Hosts.Licensing.CreateClient();
        var order = rig.Fake.OrderId();
        var body = PaymentWebhooksTests.Body(rig.Quote.AmountPaise, rig.Fixture.CheckoutClock.Now, order,
            rig.Fake.AddPayment(order, "captured"));

        await MatchAsync(goldens, "stored", await PaymentWebhooksTests.SendAsync(client, body, "event_1"));
        await MatchAsync(goldens, "duplicate", await PaymentWebhooksTests.SendAsync(client, body, "event_1"));
        await MatchAsync(goldens, "forged", await PaymentWebhooksTests.SendAsync(client, body, "event_2", "wrong-secret"));
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        await MatchAsync(goldens, "unknown provider", await client.PostAsync("/api/payments/webhooks/fixture", content));
        var oversize = new string(' ', (64 * 1024) + 1);
        await MatchAsync(goldens, "over the limit", await PaymentWebhooksTests.SendAsync(client, oversize, "event_3"));
        using var unsized = Unsized(oversize);
        await MatchAsync(goldens, "over the limit without a length", await client.PostAsync(Path, unsized));

        await LicensingPostgreSqlFixture.ExecuteAsync(rig.Fixture.Hosts.LicensingOwner,
            $"REVOKE EXECUTE ON FUNCTION {Receive} FROM licensing_runtime");
        await MatchAsync(goldens, "storage unavailable", await PaymentWebhooksTests.SendAsync(client, body, "event_4"));
        Assert.Equal(1L, await rig.Fixture.CountAsync("gateway_inbox_events"));
    }

    private static async Task MatchAsync(ScenarioGoldens goldens, string caseName, HttpResponseMessage response)
    {
        using (response)
        {
            await goldens.MatchAsync(caseName, response);
        }
    }

    private static StreamContent Unsized(string body)
    {
        var content = new StreamContent(new UnseekableBody(Encoding.UTF8.GetBytes(body)));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }

    private sealed class UnseekableBody(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
