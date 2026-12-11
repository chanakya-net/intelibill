using System.Net;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class PaymentWebhooksBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Configuration = "../../../tests/backend/licensing/browser/playwright.payment-webhooks.config.ts";
    private static readonly string[] Phases = ["webhook-reload"];

    [PaymentWebhooksBrowserFact]
    [Trait("Category", "Browser")]
    public async Task WebhookVerifiedPaymentAppearsAfterReloadWithoutBrowserVerification()
    {
        await using var session = await RazorpayCheckoutBrowserTests.Session.StartAsync(
            database,
            evidenceVariable: "PAYMENT_WEBHOOKS_EVIDENCE_DIR",
            extraSettings: new Dictionary<string, string?>
            {
                ["Payments:Razorpay:WebhookSecret"] = PaymentWebhooksTests.Secret,
                ["Payments:Razorpay:WebhookAccountId"] = PaymentWebhooksTests.Account
            });
        var (fixture, fake, run) = (session.Fixture, session.Fake, session.Run);
        RazorpayCheckoutBrowserTests.Flags.Clear(run.Evidence, "webhook-opened", "webhook-authorized", "webhook-pending",
            "webhook-verified", "webhook-applying", "webhook-applied");
        var browser = RazorpayCheckoutBrowserTests.RunAsync(output, run, session.Origin, Phases[0], Configuration, session.Timeout);

        await RazorpayCheckoutBrowserTests.Flags.WaitAsync(run.Evidence, "webhook-opened", browser, session.Timeout);
        var order = fake.OrderId();
        var payment = fake.AddPayment(order, "authorized");
        RazorpayCheckoutBrowserTests.Flags.Raise(run.Evidence, "webhook-authorized");

        await RazorpayCheckoutBrowserTests.Flags.WaitAsync(run.Evidence, "webhook-pending", browser, session.Timeout);
        Assert.Equal(0L, await fixture.CountAsync("verified_payments"));
        fake.Transition(payment, "captured");
        using var client = fixture.Hosts.Licensing.CreateClient();
        using var receipt = await PaymentWebhooksTests.SendAsync(client,
            PaymentWebhooksTests.Body(run.Quote.AmountPaise, fixture.CheckoutClock.Now, order, payment), "browser_capture");
        Assert.Equal(HttpStatusCode.NoContent, receipt.StatusCode);
        await PaymentWebhooksTests.DrainAsync(fixture.Hosts.Licensing.Services, fixture.CheckoutClock);
        await SimulatorPurchaseTests.AssertSingleFulfilmentAsync(fixture, run.Quote, 1);
        RazorpayCheckoutBrowserTests.Flags.Raise(run.Evidence, "webhook-verified");

        await RazorpayCheckoutBrowserTests.Flags.WaitAsync(run.Evidence, "webhook-applying", browser, session.Timeout);
        await fixture.Delivery.DrainAsync(source: true);
        await fixture.Delivery.DrainAsync(source: false);
        RazorpayCheckoutBrowserTests.Flags.Raise(run.Evidence, "webhook-applied");

        await browser;
        Assert.Equal(1, fake.Posts);
        await RazorpayCheckoutBrowserTests.RecordAsync(fixture, run, fake, "webhook-build-and-postgres.json", Phases,
            session.Timeout, Configuration);
    }
}

internal sealed class PaymentWebhooksBrowserFactAttribute : FactAttribute
{
    public PaymentWebhooksBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("PAYMENT_WEBHOOKS_RUN_BROWSER") != "1")
        {
            Skip = "Set PAYMENT_WEBHOOKS_RUN_BROWSER=1 after building the shipping merchant application.";
        }
    }
}
